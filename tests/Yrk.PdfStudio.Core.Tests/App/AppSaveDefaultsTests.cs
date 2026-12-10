using ACadSharp;
using ACadSharp.IO;
using CSMath;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppSaveDefaultsTests
{
    [Theory]
    [InlineData("sample.dxf", "sample (pages 1).pdf")]
    [InlineData("source.pdf", "source (pages 1).pdf")]
    public async Task Extract_pages_suggests_the_source_folder_and_name(string fileName, string suggestedName)
    {
        await using var app = new AppTestHarness();
        var source = app.PathFor(fileName);
        if (Path.GetExtension(source) == ".dxf")
        {
            var drawing = new CadDocument();
            drawing.Entities.Add(new ACadSharp.Entities.Line(new XYZ(0, 0, 0), new XYZ(100, 50, 0)));
            DxfWriter.Write(source, drawing);
        }
        else
        {
            TestPdfFactory.CreateReportPdf(source);
        }

        Assert.True(await app.Model.OpenFileInCurrentTabAsync(source));
        Assert.Equal(source, app.Model.DocumentPath);
        app.Dialogs.Answer("PickSavePdfFile", (object?)null);

        await app.Model.ExtractPagesAsync([0]);

        var dialog = Assert.Single(app.Dialogs.Named("PickSavePdfFile"));
        Assert.Equal(suggestedName, dialog.Arguments[0]);
        Assert.Equal(app.Folder, dialog.Arguments[1]);
    }
}
