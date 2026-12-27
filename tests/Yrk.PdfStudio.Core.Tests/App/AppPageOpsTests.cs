using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Security;
using Yrk.PdfStudio.Core.Pdf.Cos;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppPageOpsTests
{
    [Theory]
    [InlineData(0, 0, 500)]
    [InlineData(1, 90, 500)]
    [InlineData(2, 180, 16000)]
    [InlineData(2, 270, 500)]
    public async Task Blank_page_matches_visible_bounds(int last, int rotation, int width)
    {
        await using var app = new AppTestHarness();
        var source = app.PathFor("source.pdf");
        var pdf = CosDocument.Load(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf")));
        var page = pdf.GetPages()[last].Dictionary;
        page["Rotate"] = new CosInteger(rotation);
        page["UserUnit"] = new CosInteger(2);
        page["MediaBox"] = new CosArray([new CosInteger(0), new CosInteger(0), new CosInteger(width + 100), new CosInteger(800)]);
        page["CropBox"] = new CosArray([new CosInteger(20), new CosInteger(30), new CosInteger(width + 20), new CosInteger(730)]);
        File.WriteAllBytes(source, CosCompactWriter.Write(pdf));
        Assert.True(await app.OpenAsync(source));
        var size = AppTextEditTests.Document(app).PageSizes[last];
        Assert.Equal(rotation % 180 == 0 ? new PdfPageSize(width, 700) : new PdfPageSize(700, width), size);
        await app.Model.InsertBlankPageAsync(last == 0 ? [0] : [last, 0]);
        Assert.Equal(last + 1, app.Model.CurrentPageIndex);
        Assert.Equal(4, app.Model.Pages.Count);
        Assert.Equal(size, AppTextEditTests.Document(app).PageSizes[last + 1]);
        var output = app.PathFor("result.pdf");
        Assert.True(await app.SaveToAsync(output));
        Assert.True(await app.OpenAsync(output));
        var doc = AppTextEditTests.Document(app);
        Assert.Equal(size, doc.PageSizes[last + 1]);
        Assert.Empty(await doc.GetPageTextAsync(last + 1));
        Assert.NotEmpty(await doc.GetPageTextAsync(last));
        var blank = CosDocument.Load(File.ReadAllBytes(output)).GetPages()[last + 1];
        Assert.Equal(0, blank.Rotate);
        foreach (var key in new[] { "PieceInfo", "Annots", "UserUnit", "Metadata" })
            Assert.Null(blank.Dictionary[key]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Blank_page_checks_assembly_permission(bool allowed)
    {
        await using var app = new AppTestHarness();
        var path = app.PathFor("protected.pdf");
        var permissions = allowed ? PdfPermissions.All : PdfPermissions.All & ~PdfPermissions.Assemble;
        File.WriteAllBytes(path, PdfSecurity.Protect(IllustratorTests.Source(), new("reader", "owner", permissions)));
        app.Dialogs.Answer("PromptPassword", "reader");
        app.Dialogs.Answer("ConfirmPassword", "reader", "reader");
        app.Dialogs.Answer("AskOwnerPassword", (object?)null);
        Assert.True(await app.OpenAsync(path));
        await app.Model.InsertBlankPageAsync([0]);
        Assert.Equal(allowed ? 3 : 2, app.Model.Pages.Count);
        Assert.Equal(allowed, app.Model.IsDirty);
    }

    [Theory]
    [InlineData("rotate")]
    [InlineData("delete")]
    [InlineData("move")]
    [InlineData("insert")]
    [InlineData("extract")]
    public async Task Page_operation_save_and_reopen_preserves_count_order_and_rotation(string operation)
    {
        await using var app = new AppTestHarness();
        var source = app.PathFor("source.pdf");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf"), source);
        Assert.True(await app.OpenAsync(source));
        int[] expected = [1, 2, 3];
        var output = app.PathFor("result.pdf");
        switch (operation)
        {
            case "rotate": await app.Model.RotatePagesAsync([1], 1); break;
            case "delete":
                app.Dialogs.Answer("Confirm", true);
                await app.Model.DeletePagesAsync([1]); expected = [1, 3]; break;
            case "move": await app.Model.MovePagesAsync([2], 0); expected = [3, 1, 2]; break;
            case "insert":
                var extra = app.PathFor("extra.pdf"); File.Copy(source, extra);
                app.Dialogs.Answer("PickPdfFile", extra);
                await app.Model.InsertPagesFromFileAsync(1); expected = [1, 1, 2, 3, 2, 3]; break;
            case "extract":
                app.Dialogs.Answer("PickSavePdfFile", output);
                await app.Model.ExtractPagesAsync([0, 2]); expected = [1, 3]; break;
        }
        if (operation != "extract") Assert.True(await app.SaveToAsync(output));
        else
        {
            // Extract writes a separate PDF; save/reopen the source too to prove it retained all pages.
            var savedSource = app.PathFor("unchanged-source.pdf");
            Assert.True(await app.SaveToAsync(savedSource));
            Assert.True(await app.OpenAsync(savedSource));
            Assert.Equal(3, app.Model.Pages.Count);
        }
        Assert.True(await app.OpenAsync(output));
        Assert.Equal(expected.Length, app.Model.Pages.Count);
        var document = AppTextEditTests.Document(app);
        var parsed = CosDocument.Load(File.ReadAllBytes(output));
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Contains("Chapter " + expected[i], await document.GetPageTextAsync(i));
            Assert.Equal(operation == "rotate" && i == 1 ? 90 : 0, parsed.GetPages()[i].Rotate);
        }
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }
}


