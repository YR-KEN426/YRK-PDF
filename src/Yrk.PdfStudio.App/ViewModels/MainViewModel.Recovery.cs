using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.Core.Pdf;

namespace Yrk.PdfStudio.App.ViewModels;

/// <summary>
/// Crash recovery: while the document has unsaved changes, a copy with them is written every minute (see
/// <see cref="RecoveryStore"/>). Pending edits are applied to a private copy of the document.
/// </summary>
public sealed partial class MainViewModel
{
    private static readonly TimeSpan RecoveryInterval = TimeSpan.FromMinutes(1);

    private readonly string _recoveryId = Guid.NewGuid().ToString("N");
    private DispatcherTimer? _recoveryTimer;
    private int _editsVersion;
    private int _recoveredVersion = -1;
    private bool _writingRecovery;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(IsDirty))
        {
            OnDirtyChanged();
        }
    }

    private void OnDirtyChanged()
    {
        _editsVersion++;
        if (IsDirty)
        {
            _recoveryTimer ??= Application.Current?.Dispatcher is { } dispatcher
                ? new DispatcherTimer(RecoveryInterval, DispatcherPriority.Background, async (_, _) => await WriteRecoveryAsync(), dispatcher)
                : null;
        }
        else if (_recoveredVersion >= 0)
        {
            // Saved or discarded: the copy is no longer needed.
            RecoveryStore.Delete(_recoveryId);
            _recoveredVersion = -1;
        }
    }

    /// <summary>Writes the recovery copy when something changed since the last one.</summary>
    internal async Task WriteRecoveryAsync()
    {
        if (_writingRecovery || IsBusy || _document is not { } document || !IsDirty || _recoveredVersion == _editsVersion
            || DocumentPath is not { } original)
        {
            return;
        }

        _writingRecovery = true;
        var version = _editsVersion;
        var first = Path.Combine(RecoveryStore.Folder, _recoveryId + ".tmp");
        var second = Path.Combine(RecoveryStore.Folder, _recoveryId + ".tmp2");
        try
        {
            Directory.CreateDirectory(RecoveryStore.Folder);
            await document.SaveAsync(first);
            if (!ReferenceEquals(_document, document) || version != _editsVersion) return;
            byte[]? bytes = null;
            try
            {
                await using var copy = await _engine.OpenAsync(first, document.OpenPassword);
                (bytes, _) = await WriteProtectedChangesAsync(copy, finish: false);
            }
            catch (Exception ex)
            {
                // The native copy already contains the changes made to the open document.
                App.LogMessage("Recovery pending edits failed: " + ex);
                bytes = null;
            }

            if (!ReferenceEquals(_document, document) || version != _editsVersion) return;
            var contentMayRemain = ContentRemovalPending;
            if (bytes is not null)
            {
                if (contentMayRemain)
                {
                    try
                    {
                        var consent = new PageRemovalConsent(recovery: true);
                        var finished = await FinishPageRemovalAsync(document, bytes, consent);
                        contentMayRemain = consent.AllowUnverifiedResources || ReferenceEquals(bytes, finished);
                        bytes = finished;
                    }
                    catch (PdfException ex)
                    {
                        App.LogMessage("Recovery rewrite failed: " + ex);
                    }
                }

                await PdfTemporaryFiles.WriteDurableAsync(second, bytes);
                if (!ReferenceEquals(_document, document) || version != _editsVersion) return;
                File.Move(second, first, overwrite: true);
            }

            RecoveryStore.Keep(_recoveryId, first, original, Path.GetFileName(original), contentMayRemain, contentMayRemain && StripIllustrator);
            // Retry applying pending edits on the next tick after keeping a partial recovery.
            _recoveredVersion = bytes is null ? version - 1 : version;
        }
        catch (Exception ex) when (ex is PdfException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            // Only a safety net: try again at the next tick.
        }
        finally
        {
            _writingRecovery = false;
            TryDelete(first);
            try
            {
                File.Delete(second);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        // Saved or discarded while the copy was being written.
        if (!IsDirty)
        {
            RecoveryStore.Delete(_recoveryId);
            _recoveredVersion = -1;
        }
    }

    /// <summary>The tab is closing with its changes saved or discarded.</summary>
    internal void ForgetRecovery()
    {
        _recoveryTimer?.Stop();
        RecoveryStore.Delete(_recoveryId);
        _recoveredVersion = -1;
    }
}
