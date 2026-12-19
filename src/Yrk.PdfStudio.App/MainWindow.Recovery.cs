using System.IO;
using System.Windows.Threading;
using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.App;

/// <summary>At start: offers back the changes of files the last run could not save (it was cut off).</summary>
public partial class MainWindow
{
    public async Task OfferRecoveryAsync()
    {
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); // After the window is up.
        var entries = RecoveryStore.List();
        if (entries.Count == 0)
        {
            return;
        }

        // Thai Windows writes the year in the Buddhist era; the English screens keep the Western year.
        var culture = Loc.FormatCulture;
        var list = string.Join("\n", entries.Select(e => Loc.F("• {0} (changes of {1})", e.Name, e.SavedAt.ToString("g", culture))));
        var dialogs = new DialogService();
        if (!dialogs.AskYesNo(Loc.F(
                "YRK PDF closed before these changes were saved:\n\n{0}\n\nOpen the recovered copies? They are saved next to the originals as \"(recovered)\". If you choose No, they are deleted.",
                list)))
        {
            RecoveryStore.DeleteAllButWritten();
            return;
        }

        foreach (var entry in entries)
        {
            try
            {
                var path = RecoveryStore.Restore(entry);
                if (entry.ContentMayRemain)
                    dialogs.ShowInfo(Loc.F("The recovered file \"{0}\" still contains deleted page content. Before sharing it, extract only the pages you need into a new file.", Path.GetFileName(path)));
                await OpenInTabAsync(path);
            }
            catch (IOException ex)
            {
                dialogs.ShowError(ErrorCatalog.FileRecover, ex);
            }
        }
    }
}
