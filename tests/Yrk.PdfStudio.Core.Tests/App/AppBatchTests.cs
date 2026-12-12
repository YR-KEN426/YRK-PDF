using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf.Security;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppBatchTests
{
    [Theory]
    [InlineData(1, "report.png", "report (2).png")]
    [InlineData(2, "report-02.png", "report (2)-02.png")]
    public async Task Batch_image_export_uses_a_base_name_free_for_every_page(int pages, string existing, string renamed)
    {
        await using var app = new AppTestHarness();
        var source = CreateReport(app, pages);
        var output = Directory.CreateDirectory(app.PathFor("output")).FullName;
        byte[] before = [1, 2, 3];
        File.WriteAllBytes(Path.Combine(output, existing), before);
        app.Dialogs.Answer(nameof(IDialogService.AskBatch), new BatchRequest([source], BatchAction.Export, output));
        app.Dialogs.Answer(nameof(IDialogService.AskExport), new ExportSettings(ExportFormat.Png, [], Dpi: 72));
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.BatchCommand.ExecuteAsync(null);

        Assert.Equal(before, File.ReadAllBytes(Path.Combine(output, existing)));
        Assert.True(File.Exists(Path.Combine(output, renamed)));
        if (pages > 1) Assert.True(File.Exists(Path.Combine(output, "report (2)-01.png")));
        Assert.Equal(pages + 1, Directory.GetFiles(output).Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Normal_image_export_replaces_existing_pages_only_after_confirmation(bool confirm)
    {
        await using var app = new AppTestHarness();
        Assert.True(await app.OpenAsync(CreateReport(app, 2)));
        var existing = app.PathFor("report-02.png");
        byte[] before = [1, 2, 3];
        File.WriteAllBytes(existing, before);
        app.Dialogs.Answer(nameof(IDialogService.AskExport), new ExportSettings(ExportFormat.Png, [0, 1], Dpi: 72));
        app.Dialogs.Answer(nameof(IDialogService.PickSaveFile), app.PathFor("report.png"));
        app.Dialogs.Answer(nameof(IDialogService.Confirm), confirm);
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.ExportCommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.Confirm)));
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Equal(confirm, File.Exists(app.PathFor("report-01.png")));
        Assert.Equal(!confirm, before.AsSpan().SequenceEqual(File.ReadAllBytes(existing)));
    }

    [Fact]
    public async Task Batch_protection_publishes_the_finished_pdf_by_renaming_it()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var folder = Directory.CreateDirectory(app.PathFor("output")).FullName;
        var name = "source" + Loc.T(" (protected)") + ".pdf";
        var published = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName };
        watcher.Created += (_, e) => { if (e.Name == name) published.TrySetResult(false); };
        watcher.Renamed += (_, e) => { if (e.Name == name) published.TrySetResult(true); };
        watcher.EnableRaisingEvents = true;
        app.Dialogs.Answer(nameof(IDialogService.AskBatch), new BatchRequest([source], BatchAction.Protect, folder));
        app.Dialogs.Answer(nameof(IDialogService.AskProtection), new PdfProtection("user", "owner", PdfPermissions.All));
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.BatchCommand.ExecuteAsync(null);

        Assert.True(await published.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(Path.Combine(folder, name), Assert.Single(Directory.GetFiles(folder)));
        await using var result = await app.Engine.OpenAsync(Path.Combine(folder, name), "user");
        Assert.True(result.IsEncrypted);
    }

    [Fact]
    public async Task Batch_publication_retries_when_another_writer_claims_the_selected_name()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var target = app.PathFor("protected.pdf");
        string PickTarget() => MainViewModel.UniquePath(target, source);
        var selected = PickTarget();
        byte[] other = [1, 2, 3];
        byte[] output = [4, 5, 6];
        File.WriteAllBytes(selected, other);

        var saved = await AtomicFileWriter.WriteAsync(selected, output, overwrite: false, retryTarget: PickTarget);

        Assert.Equal(app.PathFor("protected (2).pdf"), saved);
        Assert.Equal(other, File.ReadAllBytes(target));
        Assert.Equal(output, File.ReadAllBytes(saved));
        Assert.Empty(Directory.GetFiles(app.Folder, "*.yrk-writing"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_or_cancelled_staged_write_keeps_the_confirmed_target(bool cancel)
    {
        await using var app = new AppTestHarness();
        var target = app.PathFor("existing.xlsx");
        byte[] before = [1, 2, 3];
        File.WriteAllBytes(target, before);
        using var cancellation = new CancellationTokenSource();

        Task SaveAsync() => AtomicFileWriter.WriteAsync(target, stream =>
        {
            stream.WriteByte(4);
            if (cancel) cancellation.Cancel();
            else throw new IOException("Simulated write failure.");
        }, overwrite: true, cancellation.Token);

        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(SaveAsync);
        else await Assert.ThrowsAsync<IOException>(SaveAsync);
        Assert.Equal(before, File.ReadAllBytes(target));
        Assert.Empty(Directory.GetFiles(app.Folder, "*.yrk-writing"));
    }

    private static string CreateReport(AppTestHarness app, int pages)
    {
        var source = app.PathFor("report.pdf");
        using var pdf = new PdfSharp.Pdf.PdfDocument();
        for (var i = 0; i < pages; i++) pdf.AddPage();
        pdf.Save(source);
        return source;
    }
}
