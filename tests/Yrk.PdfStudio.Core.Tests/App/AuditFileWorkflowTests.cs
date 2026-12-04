using System.Reflection;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class AuditFileWorkflowTests
{
    [Fact]
    public void Invalid_tab_path_is_compared_in_its_original_form()
    {
        const string malformed = "bad\0.pdf";
        Assert.Throws<ArgumentException>(() => Path.GetFullPath(malformed));
        Assert.Equal(malformed, OpenFilePath.FullPathOrOriginal(malformed));
    }

    [Fact]
    public async Task Single_failed_open_reports_its_file_name_only()
    {
        await using var app = new AppTestHarness();
        var path = app.PathFor("bad file.pdf");
        File.WriteAllText(path, "Not a PDF");
        await app.Model.OpenFileAsync(path);

        var error = Assert.Single(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Same(ErrorCatalog.FileOpen, error.Arguments[0]);
        Assert.Equal("bad file.pdf", Assert.Single(Assert.IsType<object[]>(error.Arguments[2])));
        Assert.False(app.Model.HasDocument);
    }

    [Fact]
    public async Task Multi_open_summary_limits_the_names_and_reports_the_total_skipped()
    {
        await using var app = new AppTestHarness();
        app.Model.ShowSkippedOpenFiles(Enumerable.Range(1, 7).Select(i => app.PathFor($"skipped-{i}.pdf")).ToArray());

        var call = Assert.Single(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        var error = Assert.IsType<ErrorInfo>(call.Arguments[0]);
        Assert.Equal(ErrorCatalog.FileOpen.Code, error.Code);
        Assert.Contains(Loc.F("Skipped {0} file(s) that could not be opened.", 7), error.Message);
        Assert.Contains("skipped-1.pdf", error.Message);
        Assert.Contains("skipped-5.pdf", error.Message);
        Assert.DoesNotContain("skipped-6.pdf", error.Message);
        Assert.Contains(Loc.F("…and {0} more", 2), error.Message);
        Assert.DoesNotContain(app.Folder, error.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Saved_signature_is_deleted_only_after_confirmation(bool confirm)
    {
        Sta.Run(() =>
        {
            var signature = new SavedSignature("example", SignatureArt.Deserialize(BackupTests.SignaturePng()));
            var store = DispatchProxy.Create<ISignatureStore, SignatureSecurityTests.TestProxy>();
            var deleted = new List<string>();
            ((SignatureSecurityTests.TestProxy)(object)store).Handle = (method, args) =>
            {
                if (method.Name == nameof(ISignatureStore.LoadAll)) return Array.Empty<SavedSignature>();
                Assert.Equal(nameof(ISignatureStore.Delete), method.Name);
                deleted.Add(Assert.IsType<string>(args![0]));
                return null;
            };
            var app = new AppTestHarness(signatureStore: store);
            try
            {
                app.Model.SavedSignatures.Add(signature);
                app.Dialogs.Answer(nameof(IDialogService.AskYesNoDefaultNo), (Func<object?[], object?>)(_ =>
                {
                    Assert.Empty(deleted);
                    Assert.Contains(signature, app.Model.SavedSignatures);
                    return confirm;
                }));

                app.Model.DeleteSignatureCommand.Execute(signature);

                var question = Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskYesNoDefaultNo)));
                Assert.Equal(Loc.T("Delete this saved signature? This cannot be undone."), question.Arguments[0]);
                if (confirm)
                {
                    Assert.Equal(signature.Id, Assert.Single(deleted));
                    Assert.DoesNotContain(signature, app.Model.SavedSignatures);
                }
                else
                {
                    Assert.Empty(deleted);
                    Assert.Contains(signature, app.Model.SavedSignatures);
                }
            }
            finally
            {
                app.Model.SavedSignatures.Remove(signature);
                app.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            return true;
        });
    }

    [Theory]
    [InlineData(Loc.English)]
    [InlineData(Loc.Thai)]
    public void Batch_size_summary_handles_change_missing_sizes_and_zero(string language)
    {
        var previous = Loc.Language;
        try
        {
            Loc.Language = language;
            Assert.Equal(Loc.F("Total size {0} → {1} ({2:P0} smaller)", "8 KB", "6 KB", 0.25),
                MainViewModel.BatchSizeSummary([(2048, 1024), (6144, 5120)]));
            Assert.Equal(Loc.F("Total size {0} → {1} ({2:P0} larger)", "4 KB", "5 KB", 0.25),
                MainViewModel.BatchSizeSummary([(4096, 5120)]));
            Assert.Equal(Loc.F("Total size {0} → {1} ({2:P0} change)", "1 KB", "1 KB", 0),
                MainViewModel.BatchSizeSummary([(1024, 1024)]));
            Assert.Equal(Loc.F("Total size {0} → {1}", Loc.F("{0} bytes", 0), "1 KB"),
                MainViewModel.BatchSizeSummary([(0, 1024)]));
            Assert.Null(MainViewModel.BatchSizeSummary([(1024, 1024), (null, 512)]));
            Assert.Null(MainViewModel.BatchSizeSummary([(1024, 1024), (512, null)]));
            Assert.Null(MainViewModel.BatchSizeSummary([]));
        }
        finally { Loc.Language = previous; }
    }
}
