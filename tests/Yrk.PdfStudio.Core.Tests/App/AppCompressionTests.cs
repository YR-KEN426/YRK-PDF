using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Compression;
using Yrk.PdfStudio.Core.Pdf.Security;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppCompressionTests
{
    [Fact]
    public async Task Compression_asks_for_owner_password_and_preserves_the_original_password()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        File.WriteAllBytes(source, PdfSecurity.Protect(File.ReadAllBytes(source), new PdfProtection("reader", "owner", PdfPermissions.Print)));
        app.Dialogs.Answer(nameof(IDialogService.PromptPassword), "reader");
        Assert.True(await app.OpenAsync(source));

        var folder = Directory.CreateDirectory(app.PathFor("output"));
        var output = Path.Combine(folder.FullName, "compressed.pdf");
        app.Dialogs.Answer(nameof(IDialogService.AskOwnerPassword), "owner");
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), output);
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.CompressCommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskOwnerPassword)));
        Assert.True(File.Exists(output));
        await using var asUser = await app.Engine.OpenAsync(output, "reader");
        Assert.True(asUser.IsEncrypted);
        Assert.False(asUser.Permissions.HasFlag(PdfPermissions.Modify));
    }

    [Fact]
    public async Task Compression_cancelled_owner_password_does_not_create_output()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        File.WriteAllBytes(source, PdfSecurity.Protect(File.ReadAllBytes(source), new PdfProtection("reader", "owner", PdfPermissions.Print)));
        app.Dialogs.Answer(nameof(IDialogService.PromptPassword), "reader");
        Assert.True(await app.OpenAsync(source));

        var folder = Directory.CreateDirectory(app.PathFor("output"));
        app.Dialogs.Answer(nameof(IDialogService.AskOwnerPassword), (string?)null);

        await app.Model.CompressCommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskOwnerPassword)));
        Assert.Empty(folder.EnumerateFileSystemInfos());
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.AskCompression)));
    }

    [Fact]
    public async Task Compression_does_not_ask_for_owner_password_for_unencrypted_file()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        Assert.True(await app.OpenAsync(source));

        var folder = Directory.CreateDirectory(app.PathFor("output"));
        var output = Path.Combine(folder.FullName, "compressed.pdf");
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), output);
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.CompressCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.AskOwnerPassword)));
        Assert.True(File.Exists(output));
        Assert.False(PdfFiles.IsEncrypted(File.ReadAllBytes(output)));
    }

    [Theory]
    [InlineData(PdfPermissions.All)]
    public async Task Compression_menu_reports_the_owner_password_requirement(PdfPermissions permissions)
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        File.WriteAllBytes(source, PdfSecurity.Protect(File.ReadAllBytes(source), new PdfProtection("reader", "owner", permissions)));
        app.Dialogs.Answer(nameof(IDialogService.PromptPassword), "reader");
        Assert.True(await app.OpenAsync(source));

        var folder = Directory.CreateDirectory(app.PathFor("output"));
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), Path.Combine(folder.FullName, "compressed.pdf"));

        await app.Model.CompressCommand.ExecuteAsync(null);

        var error = Assert.Single(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Same(ErrorCatalog.CompressionOwnerPassword, error.Arguments[0]);
        Assert.IsType<PdfRestrictedException>(error.Arguments[1]);
        Assert.Empty(folder.EnumerateFileSystemInfos());
    }

    [Fact]
    public async Task Batch_compression_distinguishes_password_failures_and_preserves_an_empty_owner_password()
    {
        await using var app = new AppTestHarness();
        var plain = File.ReadAllBytes(app.CreatePdf());
        var needsPassword = app.PathFor("needs-password.pdf");
        var restricted = app.PathFor("restricted.pdf");
        var emptyOwner = app.PathFor("empty-owner.pdf");
        File.WriteAllBytes(needsPassword, PdfSecurity.Protect(plain, new PdfProtection("reader", "owner", PdfPermissions.All)));
        File.WriteAllBytes(restricted, PdfSecurity.Protect(plain, new PdfProtection(null, "owner", PdfPermissions.Print)));
        File.WriteAllBytes(emptyOwner, ProtectedPdfFactory.Legacy(plain, 3, "V2", "reader", ""));

        var folder = app.PathFor("output");
        app.Dialogs.Answer(nameof(IDialogService.AskBatch), new BatchRequest([needsPassword, restricted, emptyOwner], BatchAction.Compress, folder));
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.BatchCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        var summary = Assert.IsType<string>(Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskYesNo))).Arguments[0]);
        Assert.Contains(ErrorCatalog.BatchPassword.Code, Assert.Single(summary.Split('\n'), line => line.Contains("needs-password.pdf", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains(ErrorCatalog.BatchProtected.Code, Assert.Single(summary.Split('\n'), line => line.Contains("restricted.pdf", StringComparison.Ordinal)), StringComparison.Ordinal);
        var output = Assert.Single(Directory.EnumerateFileSystemEntries(folder));
        Assert.Equal(Path.Combine(folder, "empty-owner (compressed).pdf"), output);
        var sizeSummary = MainViewModel.BatchSizeSummary([(new FileInfo(emptyOwner).Length, new FileInfo(output).Length)]);
        Assert.Contains(Assert.IsType<string>(sizeSummary), summary);
        var saved = PdfSecurity.Open(File.ReadAllBytes(output), null, PdfPermissions.Modify);
        Assert.True(saved.Crypt?.IsOwner);
        await using var asUser = await app.Engine.OpenAsync(output, "reader");
        Assert.True(asUser.IsEncrypted);
        Assert.False(asUser.Permissions.HasFlag(PdfPermissions.Copy));
    }
}
