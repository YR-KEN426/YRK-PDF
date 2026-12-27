using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Compression;

namespace Yrk.PdfStudio.App.ViewModels;

/// <summary>Page tools (rotate, delete, move, insert, extract, split) and file tools (combine, images, compress).</summary>
public sealed partial class MainViewModel
{
    /// <summary>The open document has changes in memory (page tools or committed overlays) not yet saved.</summary>
    private bool _documentModified;

    private IAsyncRelayCommand? _combineFilesCommand;
    private IAsyncRelayCommand? _imagesToPdfCommand;
    private IAsyncRelayCommand? _compressCommand;
    private IAsyncRelayCommand? _splitCommand;

    public IAsyncRelayCommand CombineFilesCommand => _combineFilesCommand ??= new AsyncRelayCommand(CombineFilesAsync);

    public IAsyncRelayCommand ImagesToPdfCommand => _imagesToPdfCommand ??= new AsyncRelayCommand(ImagesToPdfAsync);

    public IAsyncRelayCommand CompressCommand => _compressCommand ??= new AsyncRelayCommand(CompressAsync);

    public IAsyncRelayCommand SplitCommand => _splitCommand ??= new AsyncRelayCommand(SplitAsync);

    // --- Page tools (called by the view with the selected pages) ----------------------------------

    public PageClipboard PageClipboard { get; set; } = Services.PageClipboard.Shared;

    public bool CanCopyPages => HasDocument && !IsBusy && _document is { } document
        && AllowsPageCopy(document);

    public bool CanPastePages => HasDocument && !IsBusy && _document is { } document
        && (document.Permissions & Core.Pdf.Security.PdfPermissions.Assemble) != 0;

    public bool CanCutPages(IReadOnlyList<int> pages) => CanCopyPages && CanPastePages
        && pages.Count > 0 && pages.Distinct().Count() < Pages.Count;

    public async Task<bool> CopyPagesAsync(IReadOnlyList<int> pages, bool cut = false)
    {
        if (!CanCopyPages || (cut && !CanCutPages(pages)) || _document is not { } document
            || pages.Count == 0 || pages.Any(p => p < 0 || p >= document.PageCount)
            || !await EnsureAllowedAsync(Core.Pdf.Security.PdfPermissions.Copy | Core.Pdf.Security.PdfPermissions.Assemble, "extract its pages")
            || BlockedByTextEdits() || !PageClipboard.ConfirmReplace(_dialogs)) return false;

        var sorted = pages.Distinct().Order().ToArray();
        string? path = null;
        var published = false;
        var done = await RunBusyAsync("Extracting pages…", async () =>
        {
            path = PageClipboard.Allocate();
            await ExtractUserPagesAsync(document, sorted, path);
            try
            {
                PageClipboard.Publish(path, sorted.Length, cut);
                published = true;
            }
            catch (Exception ex) { _dialogs.ShowError(ErrorCatalog.PageClipboardWrite, ex); }
        });
        if (!done || !published)
        {
            if (path is not null) PageClipboard.DeleteOwned(path);
            return false;
        }
        if (cut && await DeletePagesCoreAsync(sorted, confirm: false, cutPath: path)) PageClipboard.MarkCut(path!);
        return true;
    }

    public async Task PastePagesAsync(int insertIndex)
    {
        if (!CanPastePages) return;
        PageClipboard.Source? source;
        try { source = PageClipboard.ReadSource(); }
        catch (Exception ex) { _dialogs.ShowError(ErrorCatalog.PageClipboardWrite, ex); return; }
        if (source is null)
        {
            _dialogs.ShowError(ErrorCatalog.PageClipboardMissing);
            return;
        }
        await InsertPagesAsync(source.Path, insertIndex, pasted: true, clipboardSource: source);
    }

    public Task RotatePagesAsync(IReadOnlyList<int> pages, int quarterTurns) =>
        RunPageToolAsync("Rotating…", async document =>
        {
            await RotatePagesTrackedAsync(document, pages, quarterTurns);
            _undo.Push(
                () => _ = RunPageToolAsync("Rotating…", d => RotatePagesTrackedAsync(d, pages, -quarterTurns), pages[0]),
                () => _ = RunPageToolAsync("Rotating…", d => RotatePagesTrackedAsync(d, pages, quarterTurns), pages[0]),
                pageStep: true);
        }, pages[0], commitFirst: true);

    public Task DeletePagesAsync(IReadOnlyList<int> pages) => DeletePagesCoreAsync(pages);

    private async Task<bool> DeletePagesCoreAsync(IReadOnlyList<int> pages, bool confirm = true, string? cutPath = null)
    {
        if (_document is null)
        {
            return false;
        }

        if (pages.Count >= _document.PageCount)
        {
            _dialogs.ShowError(ErrorCatalog.PageKeepOne);
            return false;
        }

        var label = pages.Count == 1 ? Loc.F("page {0}", pages[0] + 1) : Loc.F("{0} pages ({1})", pages.Count, FormatPageList(pages));
        var deletionQuestion = confirm ? Loc.F("Delete {0}?\n\nUndo (Ctrl+Z) brings the pages back. Nothing changes on disk until you save.", label) : null;

        var sorted = pages.Distinct().Order().ToArray();
        var focus = Math.Max(0, sorted[0] - 1);
        var clipboard = PageClipboard;
        return await RunPageToolAsync("Deleting pages…", async document =>
        {
            var removed = await SnapshotPagesAsync(document, sorted);
            var removedMarks = await DeletePagesWithReadingMarksAsync(document, sorted);
            _undo.KeepOnlyPageSteps();
            _undo.Push(
                () => _ = RunPageToolAsync("Restoring pages…", async d =>
                {
                    await RestorePagesAsync(d, removed, sorted);
                    RestoreReadingMarks(d, removedMarks);
                    if (cutPath is not null) clipboard.CancelCut(cutPath);
                }, sorted[0]),
                () => _ = RunPageToolAsync("Deleting pages…", async d =>
                {
                    removedMarks = await DeletePagesWithReadingMarksAsync(d, sorted);
                    if (cutPath is not null) clipboard.MarkCut(cutPath);
                }, focus),
                pageStep: true);
        }, focus, commitFirst: true, deletingPages: true, deletionQuestion: deletionQuestion);
    }

    /// <summary>Moves <paramref name="pages"/> so they start at <paramref name="destination"/> (index after removal).</summary>
    public Task MovePagesAsync(IReadOnlyList<int> pages, int destination)
    {
        if (_document is null)
        {
            return Task.CompletedTask;
        }

        var sorted = pages.Distinct().Order().ToArray();
        var before = Enumerable.Range(0, _document.PageCount).ToList();
        var after = SimulateMove(before, sorted, destination);
        if (after.SequenceEqual(before))
        {
            return Task.CompletedTask;
        }

        return RunPageToolAsync("Moving pages…", async document =>
        {
            await MovePagesWithReadingMarksAsync(document, sorted, destination);
            _undo.KeepOnlyPageSteps(); // Other steps (e.g. annotations) refer to the old page numbers.
            _undo.Push(
                () => _ = RunPageToolAsync("Moving pages…", d => ReorderAsync(d, after, before), sorted[0]),
                () => _ = RunPageToolAsync("Moving pages…", d => ReorderAsync(d, before, after), destination),
                pageStep: true);
        }, destination, commitFirst: true);
    }

    public async Task InsertPagesFromFileAsync(int insertIndex)
    {
        if (_document is null || _dialogs.PickPdfFile() is not { } path)
        {
            return;
        }

        await InsertPagesAsync(path, insertIndex);
    }

    private async Task<bool> InsertPagesAsync(string path, int insertIndex, bool pasted = false,
        PageClipboard.Source? clipboardSource = null)
    {
        var source = await OpenSourceAsync(path);
        if (source is null)
        {
            return false;
        }

        await using (source)
        {
            if (!AllowsPageCopy(source))
            {
                _dialogs.ShowError(ErrorCatalog.PageSourceRestricted);
                return false;
            }
            return await InsertSourceAsync(insertIndex, async document =>
            {
                await InsertWithUndoAsync(document, source, insertIndex, clipboardSource);
                var count = source.PageCount;
                StatusMessage = pasted ? Loc.F("Pasted {0} pages", count) : count == 1
                    ? Loc.F("Inserted 1 page from {0}", Path.GetFileName(path))
                    : Loc.F("Inserted {0} pages from {1}", count, Path.GetFileName(path));
            });
        }
    }

    public async Task InsertBlankPageAsync(IReadOnlyList<int> pages)
    {
        if (_document is null || pages.Count == 0) return;
        var last = pages.Max();
        await InsertSourceAsync(last + 1, async document =>
        {
            // Match the PDFium viewport, including crop, rotation and its handling of UserUnit.
            var size = document.PageSizes[last];
            var bytes = PdfDrawing.Create([new(size.Width, size.Height, [])]);
            await using var blank = await _engine.OpenBytesAsync(bytes, "blank.pdf");
            await InsertWithUndoAsync(document, blank, last + 1, null);
            StatusMessage = Loc.T("Inserted blank page");
        });
    }

    private Task<bool> InsertSourceAsync(int insertIndex, Func<IPdfDocument, Task> change) =>
        RunPageToolAsync("Inserting pages…", change, insertIndex, commitFirst: true);

    private async Task InsertWithUndoAsync(IPdfDocument document, IPdfDocument source, int insertIndex,
        PageClipboard.Source? clipboardSource)
    {
        var count = source.PageCount;
        await InsertPagesWithReadingMarksAsync(document, source, insertIndex);
        var inserted = Enumerable.Range(insertIndex, count).ToArray();
        if (clipboardSource is { IsPageCopy: true })
            _pastedCuts.Add(new(PageClipboard, clipboardSource,
                inserted.Select(i => ReadingMarkPageOrder(document)[i]).ToArray()));
        PageSnapshot? copy = null; // Taken when first undone, for redo (the source file may change).
        RemovedReadingMarks removedMarks = new([], _readingMarksGeneration);
        _undo.KeepOnlyPageSteps();
        _undo.Push(
            () => _ = RunPageToolAsync("Removing inserted pages…", async d =>
            {
                copy ??= await SnapshotPagesAsync(d, inserted);
                _nonPageContentRemoved = true; // Undoing an insertion has no deletion confirmation.
                removedMarks = await DeletePagesWithReadingMarksAsync(d, inserted);
            }, Math.Max(0, insertIndex - 1)),
            () => _ = RunPageToolAsync("Inserting pages…", async d =>
            {
                if (copy is null) return;
                await InsertPagesWithReadingMarksAsync(d, copy.Document, insertIndex, pageIds: copy.PageIds);
                RestoreReadingMarks(d, removedMarks);
            }, insertIndex),
            pageStep: true);
    }

    // Page identities survive moves and page undo/redo. A paste undone (or partly deleted) is
    // absent from the pending set until all its pages are restored; only a durable save can ack it.
    private sealed record PastedCut(PageClipboard Clipboard, PageClipboard.Source Source, IReadOnlyList<int> PageIds);
    private readonly List<PastedCut> _pastedCuts = [];

    private void AcknowledgeSavedCuts()
    {
        var order = _readingMarkPageOrder?.ToHashSet();
        foreach (var paste in _pastedCuts)
            if (order is not null && paste.PageIds.All(order.Contains)) paste.Clipboard.MarkPasted(paste.Source);
    }

    private static bool AllowsPageCopy(IPdfDocument document) =>
        (document.Permissions & (Core.Pdf.Security.PdfPermissions.Copy | Core.Pdf.Security.PdfPermissions.Assemble))
            == (Core.Pdf.Security.PdfPermissions.Copy | Core.Pdf.Security.PdfPermissions.Assemble);

    public async Task ExtractPagesAsync(IReadOnlyList<int> pages)
    {
        if (!await EnsureAllowedAsync(Core.Pdf.Security.PdfPermissions.Assemble, "extract its pages")
            || _document is not { } document || !ConfirmUnappliedRedactions())
        {
            return;
        }

        var source = GetSaveSourcePath(document);
        var name = $"{Path.GetFileNameWithoutExtension(source)} ({Loc.F("pages {0}", FormatPageList(pages))}).pdf";
        if (_dialogs.PickSavePdfFile(name, Path.GetDirectoryName(source), "Extract pages") is not { } path
            || !CheckNotOpenFile(path))
        {
            return;
        }

        if (BlockedByTextEdits())
        {
            return;
        }

        await RunBusyAsync("Extracting pages…", async () =>
        {
            await ExtractUserPagesAsync(document, pages, path);
            StatusMessage = Loc.F("Saved {0}", Path.GetFileName(path));
        });
    }

    private async Task ExtractUserPagesAsync(IPdfDocument document, IReadOnlyList<int> pages, string path)
    {
        var consent = new PageRemovalConsent();
        var (copy, signed) = await PrepareExtractionSourceAsync(document, consent);
        await using var prepared = copy;
        await ExtractPreparedPagesAsync(document, prepared, pages, path, signed, consent);
    }

    private async Task<(IPdfDocument? Copy, bool Signed)> PrepareExtractionSourceAsync(IPdfDocument document, PageRemovalConsent consent)
    {
        if (!ContentRemovalPending && _placedItems.Count == 0 && _fieldEdits.Count == 0 && _fieldLooks.Count == 0)
        {
            var original = await ReadOriginalDiskBytesAsync(document.FilePath) ?? await ReadForWarningsAsync(document);
            return (null, await MayHaveSignaturesAsync(original, document.OpenPassword));
        }

        // Preserve the hidden annotations and the undo steps in the open document.
        var native = await document.SaveToBytesAsync();
        var signed = await MayHaveSignaturesAsync(native, document.OpenPassword);
        await using var copy = await _engine.OpenBytesAsync(native, document.FilePath, document.OpenPassword);
        var (edited, _) = await WriteProtectedChangesAsync(copy, finish: true, consent);
        return (await _engine.OpenBytesAsync(edited, document.FilePath, document.OpenPassword), signed);
    }

    /// <summary>PDFium can open some damaged files that cannot be checked here. Their extracted pages are cleaned as if signed.</summary>
    private static Task<bool> MayHaveSignaturesAsync(byte[] pdf, string? password) => Task.Run(() =>
    {
        try
        {
            return PdfPageRemoval.HasSignatures(pdf, password);
        }
        catch (PdfException)
        {
            return true;
        }
    });

    private async Task<bool> HasUncertainSignedEditsAsync(IPdfDocument document)
    {
        try
        {
            var original = await ReadOriginalDiskBytesAsync(document.FilePath);
            return original is null || await Task.Run(() => PdfPageRemoval.HasUncertainSignedEdits(original, document.OpenPassword));
        }
        catch (PdfException)
        {
            return true;
        }
    }

    private async Task ExtractPreparedPagesAsync(IPdfDocument document, IPdfDocument? prepared, IReadOnlyList<int> pages,
        string path, bool signed, PageRemovalConsent consent)
    {
        var extracted = await (prepared ?? document).ExtractPagesToBytesAsync(pages);
        if (_contentRemoved || signed || _recoveredRemoval)
            extracted = await FinishPageRemovalAsync(extracted, path, null, pages.Count, removeSignatures: signed,
                removed: (signed || _pagesRemoved || _recoveredRemoval,
                    new(_replacedFormValues, StringComparer.Ordinal), true), consent: consent);
        else
            extracted = await Task.Run(() => PdfPageRemoval.StripIllustrator(extracted));
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".yrk-writing";
        try
        {
            await PdfTemporaryFiles.WriteDurableAsync(temp, extracted);
            File.Move(temp, path, overwrite: true);
        }
        finally { TryDelete(temp); }
    }

    // --- File tools ------------------------------------------------------------------------------

    /// <summary>A bookmark title cut to a length that keeps the full path well under Windows' limit.</summary>
    private static string Shorten(string title)
    {
        title = title.Replace(": ", " - ", StringComparison.Ordinal); // A colon cannot be in a file name.
        return title.Length <= 80 ? title : title[..80].TrimEnd();
    }

    private async Task SplitAsync()
    {
        if (!await EnsureAllowedAsync(Core.Pdf.Security.PdfPermissions.Assemble, "split it"))
        {
            return;
        }

        if (_document is not { } document || !ConfirmUnappliedRedactions())
        {
            return;
        }

        var source = GetSaveSourcePath(document);
        if (_dialogs.AskSplit(document.PageCount, Path.GetDirectoryName(source)!, await document.GetBookmarksAsync()) is not { } plan)
        {
            return;
        }

        // Split at bookmarks: "01 - Chapter title.pdf", numbered so the files sort in the document's order.
        var baseName = Path.GetFileNameWithoutExtension(source);
        var digits = Math.Max(2, plan.Parts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
        var outputs = plan.Parts
            .Select((part, i) => Path.Combine(plan.Folder, plan.Titles is { } titles
                ? $"{(i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(digits, '0')} - {Sanitize(Shorten(titles[i] is { Length: > 0 } t ? t : baseName))}.pdf"
                : $"{baseName} (part {i + 1}).pdf"))
            .ToList();
        var existing = outputs.Count(File.Exists);
        if (existing > 0 && !_dialogs.Confirm(Loc.F("{0} of the {1} files already exist in this folder. Replace them?", existing, outputs.Count)))
        {
            return;
        }

        if (outputs.Any(path => !CheckNotOpenFile(path)))
        {
            return;
        }

        if (BlockedByTextEdits())
        {
            return;
        }

        await RunBusyAsync("Splitting…", async () =>
        {
            var consent = new PageRemovalConsent();
            var (copy, signed) = await PrepareExtractionSourceAsync(document, consent);
            await using var prepared = copy;
            // Check all parts before publishing any of them, so declining the resource warning
            // on a later part leaves every destination untouched.
            var staged = outputs.Select(path => path + "." + Guid.NewGuid().ToString("N") + ".yrk-writing").ToList();
            try
            {
                for (var i = 0; i < plan.Parts.Count; i++)
                {
                    StatusMessage = Loc.T("Splitting…") + $" {i + 1}/{plan.Parts.Count}";
                    await ExtractPreparedPagesAsync(document, prepared, plan.Parts[i], staged[i], signed, consent);
                }
                for (var i = 0; i < outputs.Count; i++) File.Move(staged[i], outputs[i], overwrite: true);
            }
            finally { foreach (var path in staged) TryDelete(path); }

            StatusMessage = Loc.F("Saved {0} files to {1}", outputs.Count, plan.Folder);
        });
    }

    private async Task CombineFilesAsync()
    {
        var initial = _document is null ? [] : new[] { _document.FilePath };
        if (_dialogs.AskCombine(initial) is not { Count: > 0 } files)
        {
            return;
        }

        bool IsInput(string path) => files.Any(file => RecentFiles.SameFile(file, path));
        var markedInputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (ReadingDataTabs)
        {
            foreach (var reference in ReadingDataTabs)
                if (reference.TryGetTarget(out var tab) && tab.HasRedactionMarks
                    && tab._document is { } document && IsInput(document.FilePath))
                    markedInputs.Add(document.FilePath);
        }
        if (markedInputs.Count > 0 && !_dialogs.AskYesNoDefaultNo(Loc.F(
            "These files have unapplied redaction marks:\n{0}\n\nThe text and images under the marks will remain in the combined PDF. Continue without redacting?",
            string.Join(Environment.NewLine, markedInputs))))
        {
            return;
        }

        var suggested = Path.GetFileNameWithoutExtension(files[0]) + Loc.T(" (combined)") + ".pdf";
        if (_dialogs.PickSavePdfFile(suggested, Path.GetDirectoryName(files[0]), "Save combined PDF") is not { } output)
        {
            return;
        }

        if (IsInput(output))
        {
            _dialogs.ShowError(ErrorCatalog.PageCombineName);
            return;
        }

        var sources = new List<IPdfDocument>();
        string? savedPath = null;
        try
        {
            foreach (var file in files)
            {
                if (await OpenSourceAsync(file) is not { } source)
                {
                    return;
                }

                sources.Add(source);
            }

            if (ConfirmDocumentWrite(new(output)) is not { } target) return;
            if (IsInput(target.Path))
            {
                _dialogs.ShowError(ErrorCatalog.PageCombineName);
                return;
            }
            await RunBusyAsync("Combining…", async () =>
            {
                var folder = Path.GetDirectoryName(Path.GetFullPath(target.Path))!;
                var tempPath = Path.Combine(folder, $"~{Guid.NewGuid():N}.yrk-combining");
                try
                {
                    await _engine.CombineAsync(sources, tempPath);
                    if (await ConfirmStagedDocumentWriteAsync(target, tempPath) is not { } staged) return;
                    tempPath = staged.TempPath;
                    if (IsInput(staged.Target.Path))
                    {
                        _dialogs.ShowError(ErrorCatalog.PageCombineName);
                        return;
                    }

                    File.Move(tempPath, staged.Target.Path, overwrite: true);
                    savedPath = staged.Target.Path;
                }
                finally { TryDelete(tempPath); }
            });
        }
        finally
        {
            foreach (var source in sources)
            {
                await source.DisposeAsync();
            }
        }

        if (savedPath is not null) await OpenFileAsync(savedPath);
    }

    private async Task ImagesToPdfAsync()
    {
        if (_dialogs.AskImagesToPdf() is not { } request)
        {
            return;
        }

        var suggested = Path.GetFileNameWithoutExtension(request.Files[0]) + (request.Files.Count > 1 ? " and more" : string.Empty) + ".pdf";
        if (_dialogs.PickSavePdfFile(suggested, Path.GetDirectoryName(request.Files[0]), "Save PDF") is not { } output
            || !CheckNotOpenFile(output))
        {
            return;
        }

        var done = await RunBusyAsync("Creating PDF…", async () =>
        {
            var inputs = new List<PdfImageInput>();
            foreach (var file in request.Files)
            {
                inputs.Add(await Task.Run(() => ImageInputLoader.Load(file)));
            }

            await _engine.CreateFromImagesAsync(inputs, request.Options, output);
        });

        if (done)
        {
            await OpenFileAsync(output);
        }
    }

    private async Task CompressAsync()
    {
        if (_document is null || IsBusy
            || !await EnsureAllowedAsync(Core.Pdf.Security.PdfPermissions.Modify, "change it"))
        {
            return;
        }

        // Compression reads the file on disk, so unsaved changes must be saved (or left out) first.
        if (!await ConfirmDiscardOrSaveAsync() || _document is not { } document || !ConfirmUnappliedRedactions())
        {
            return;
        }

        if (_dialogs.AskCompression() is not { } options)
        {
            return;
        }

        var source = document.FilePath;
        var saveSource = GetSaveSourcePath(document);
        var password = _password;
        var signatureCount = 0;
        if (!await RunBusyAsync("Checking signatures…", async () =>
            signatureCount = await PdfCompressor.CountSignatureValuesAsync(source, password),
            ex => ex switch
            {
                PdfCompressionUnsupportedException => ErrorCatalog.CompressionStreamEncryption,
                PdfPasswordRequiredException => ErrorCatalog.SecurityUnlock,
                _ => ErrorCatalog.PageOperation,
            }))
        {
            return;
        }

        if (signatureCount > 0 && !_dialogs.ConfirmCompressionWithSignatures(Loc.F("This file has {0} digital signature(s). The compressed copy will not have digital signatures (the signature images stay, but they cannot verify the document). The original file is not changed. If you need to send the signed document, send the original.", signatureCount)))
        {
            return;
        }

        var suggested = Path.GetFileNameWithoutExtension(saveSource) + Loc.T(" (compressed)") + ".pdf";
        if (_dialogs.PickSavePdfFile(suggested, Path.GetDirectoryName(saveSource), "Save compressed copy") is not { } output
            || !CheckNotOpenFile(output))
        {
            return;
        }

        PdfCompressionResult? result = null;
        var done = await RunBusyAsync("Compressing…", async () =>
            result = await PdfCompressor.CompressAsync(source, password, output, options, new WpfImageCodec(), signatureCount, default),
            ex => ex switch
            {
                PdfRestrictedException => ErrorCatalog.CompressionOwnerPassword,
                PdfCompressionUnsupportedException => ErrorCatalog.CompressionStreamEncryption,
                PdfPasswordRequiredException => ErrorCatalog.SecurityUnlock,
                _ => ErrorCatalog.PageOperation,
            });
        if (!done || result is null)
        {
            return;
        }

        var summary = $"{FormatSize(result.OriginalSize)} → {FormatSize(result.CompressedSize)}";
        var smaller = result.CompressedSize < result.OriginalSize;
        var message = smaller
            ? Loc.F("Saved \"{0}\": {1} ({2:P0} smaller, {3} image(s) recompressed).", Path.GetFileName(output), summary, result.Reduction, result.ImagesRecompressed)
            : Loc.F("Saved \"{0}\", but it is not smaller ({1}). This PDF has little to compress.", Path.GetFileName(output), summary);
        if (result.SignatureValuesRemoved > 0)
        {
            message += "\n" + Loc.T("Removed the digital signatures from the copy");
        }

        var openPrompt = smaller ? Loc.T("Open the compressed copy?") : Loc.T("Open it anyway?");
        if (_dialogs.AskYesNo(message + "\n\n" + openPrompt))
        {
            await OpenFileAsync(output);
        }
    }

    // --- Helpers ---------------------------------------------------------------------------------

    /// <summary>
    /// Runs a page-structure change on the open document, then rebuilds the page list around
    /// <paramref name="focusPage"/>. Overlays are committed first because page numbers change.
    /// </summary>
    private async Task<bool> RunPageToolAsync(string busyText, Func<IPdfDocument, Task> change, int focusPage, bool commitFirst = false,
        bool keepRedactionMarks = true, bool deletingPages = false, string? deletionQuestion = null)
    {
        if (IsBusy || !ConfirmFirstEdit() || !await EnsureAllowedAsync(Core.Pdf.Security.PdfPermissions.Assemble, "rearrange its pages") || _document is not { } document)
        {
            return false;
        }

        if (BlockedByTextEdits())
        {
            return false;
        }

        if (_fieldLooks.Count > 0)
        {
            // Field fonts and pictures are written when saving, by each widget's place on its page.
            _dialogs.ShowInfo("Save the filled-in form first (Ctrl+S), then use the page tools.");
            return false;
        }

        if (commitFirst)
        {
            await _signatureFirstPassTask;
            if (document != _document || IsBusy) return false;
            if (!deletingPages && HasSignatures && !_dialogs.Confirm(Loc.T("Editing this item will make digital signatures show that the document was changed after signing. Continue?")))
                return false;
        }

        var declined = false;
        return await RunBusyAsync(busyText, async () =>
        {
            // Asked while busy: another page command in between would shift the page numbers.
            if (commitFirst && deletingPages
                && (!await ConfirmPageDeletionAsync(document, deletionQuestion) || document != _document))
            {
                declined = true;
                return;
            }

            try
            {
                if (commitFirst)
                {
                    await CommitOverlaysAsync(document);
                }

                await change(document);
                _documentModified = true;
            }
            finally
            {
                if (document == _document)
                {
                    RebuildPages(focusPage, keepRedactionMarks); // Also after a failure: PDFium may have changed part of the structure.
                }
            }
        }) && !declined;
    }

    // --- Copies of removed pages, for undo -------------------------------------------------------

    /// <summary>Pages copied into a temporary PDF so a delete can be undone. Removed with the edits.</summary>
    private sealed record PageSnapshot(IPdfDocument Document, string? Path, IReadOnlyList<int> PageIds);

    private readonly List<PageSnapshot> _pageSnapshots = [];

    /// <summary>Where page copies live while the app runs; left-overs from a crash are removed at the next start.</summary>
    public static string PageSnapshotFolder => PdfTemporaryFiles.Shared.GetFolder("undo");

    private async Task<PageSnapshot> SnapshotPagesAsync(IPdfDocument document, IReadOnlyList<int> sortedPages)
    {
        var order = ReadingMarkPageOrder(document);
        var pageIds = sortedPages.Select(index => order[index]).ToArray();
        if (document.IsEncrypted)
        {
            var bytes = await document.ExtractPagesToBytesAsync(sortedPages);
            var memory = new PageSnapshot(await _engine.OpenBytesAsync(bytes, document.FilePath), null, pageIds);
            _pageSnapshots.Add(memory);
            return memory;
        }

        Directory.CreateDirectory(PageSnapshotFolder);
        var path = Path.Combine(PageSnapshotFolder, Guid.NewGuid().ToString("N") + ".pdf");
        await document.ExtractPagesAsync(sortedPages, path);
        var snapshot = new PageSnapshot(await _engine.OpenAsync(path), path, pageIds);
        _pageSnapshots.Add(snapshot);
        return snapshot;
    }

    /// <summary>Puts copied pages back where they were: page i of the copy goes to <paramref name="sortedPages"/>[i].</summary>
    private async Task RestorePagesAsync(IPdfDocument document, PageSnapshot snapshot, int[] sortedPages)
    {
        for (var i = 0; i < sortedPages.Length; i++)
        {
            await InsertPagesWithReadingMarksAsync(document, snapshot.Document, sortedPages[i], [i], [snapshot.PageIds[i]]);
        }
    }

    private void ReleasePageSnapshots()
    {
        foreach (var snapshot in _pageSnapshots)
        {
            _ = ReleaseAsync(snapshot);
        }

        _pageSnapshots.Clear();

        static async Task ReleaseAsync(PageSnapshot snapshot)
        {
            await snapshot.Document.DisposeAsync();
            if (snapshot.Path is { } path) TryDelete(path);
        }
    }

    private void RebuildPages(int focusPage, bool keepRedactionMarks = true)
    {
        if (HasSignatures) OnPropertyChanged(nameof(SignatureBannerText));
        ClearSavedItemSelection();
        if (_document is not { } document)
        {
            return;
        }

        ClearSearch();
        CancelPageGesture();
        ClearTextSelection();
        SelectedComment = null;
        foreach (var page in Pages)
        {
            page.CancelPendingRender();
            page.PendingThumbnail?.Cancel();
        }

        var pages = document.PageSizes.Select((size, index) => new PageViewModel(index, size)).ToList();
        _maxPageWidthPoints = pages.Count == 0 ? 0 : pages.Max(page => page.WidthPoints);
        _keepRedactionMarks = keepRedactionMarks;
        try
        {
            Pages = new ObservableCollection<PageViewModel>(pages);
        }
        finally
        {
            _keepRedactionMarks = false;
        }

        CompleteReadingMarkPageChange(document);
        if (keepRedactionMarks && _readingMarkPageOrder is { } identities && identities.Count != pages.Count)
        {
            // A page job failed part-way, so which page is which is unknown. Drop the marks (the error was shown)
            // and give the pages new identities, so later page steps cannot put an old mark on another page.
            ClearRedactionMarks();
            _readingMarkPageOrder = pages.Select(_ => _nextReadingMarkPageId--).ToList();
        }

        if (keepRedactionMarks) RemapRedactionMarks(); // Marks follow their pages (by page identity), turned as the pages are.
        RefreshReadingMarks();
        // Page tools discard text editors. Their old page numbers/coordinates must go too.
        _textEditFrames.Clear();
        var focus = Math.Clamp(focusPage, 0, Math.Max(0, pages.Count - 1));
        _currentPageIndex = focus;
        ApplyZoom(_zoomMode == ZoomMode.Custom ? _zoom : ComputeFitZoom(_zoomMode), keepAnchor: false);
        if (pages.Count > 0)
        {
            RequestScroll(_pageTops[focus] - PageGap, navigationTarget: focus);
        }

        RaiseDocumentPropertiesChanged();
        OnEditsChanged();
        _ = LoadBookmarksAsync(document);
        _ = LoadCommentsAsync(document);
    }

    /// <summary>Runs work with the UI disabled; reports PDF and file errors. Returns false on failure.</summary>
    private async Task<bool> RunBusyAsync(string busyText, Func<Task> work, Func<Exception, ErrorInfo>? errorFor = null)
    {
        busyText = Loc.T(busyText);
        if (IsBusy)
        {
            return false;
        }

        CommitEditsRequested?.Invoke(this, EventArgs.Empty);
        IsBusy = true;
        StatusMessage = busyText;
        try
        {
            await work();
            return true;
        }
        catch (OperationCanceledException)
        {
            StatusMessage = string.Empty;
            return false;
        }
        catch (Exception ex) when (ex is PdfException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            _dialogs.ShowError(errorFor?.Invoke(ex) ?? ErrorCatalog.PageOperation, ex);
            return false;
        }
        finally
        {
            IsBusy = false;
            if (StatusMessage == busyText || StatusMessage.EndsWith('…'))
            {
                StatusMessage = string.Empty;
            }
        }
    }

    /// <summary>Opens another PDF for reading (asking for its password if needed); null if cancelled or unreadable.</summary>
    private async Task<IPdfDocument?> OpenSourceAsync(string path)
    {
        string? password = null;
        while (true)
        {
            try
            {
                return await _engine.OpenAsync(path, password);
            }
            catch (PdfPasswordRequiredException ex)
            {
                password = _dialogs.PromptPassword(Path.GetFileName(path), ex.PasswordWasWrong);
                if (password is null)
                {
                    return null;
                }
            }
            catch (Exception ex) when (ex is PdfException or IOException or UnauthorizedAccessException)
            {
                ReportOpenError(ErrorCatalog.FileOpen, path, ex);
                return null;
            }
        }
    }

    /// <summary>Writing over the open document would fail (it is being read), so stop early with a clear message.</summary>
    private bool CheckNotOpenFile(string path)
    {
        if (_document is not null
            && (string.Equals(Path.GetFullPath(path), Path.GetFullPath(_document.FilePath), StringComparison.OrdinalIgnoreCase)
                || (File.Exists(path) && FileIdentity.AreSameFile(_document.FilePath, path))))
        {
            _dialogs.ShowError(ErrorCatalog.PageOutputName);
            return false;
        }

        return true;
    }

    /// <summary>Applies the moves that turn page order <paramref name="from"/> into <paramref name="to"/>.</summary>
    private async Task ReorderAsync(IPdfDocument document, IReadOnlyList<int> from, List<int> to)
    {
        var current = from.ToList();
        for (var position = 0; position < to.Count; position++)
        {
            var at = current.IndexOf(to[position]);
            if (at != position)
            {
                await MovePagesWithReadingMarksAsync(document, [at], position);
                current = SimulateMove(current, [at], position);
            }
        }
    }

    /// <summary>Mirrors FPDF_MovePages: take the pages out (keeping their order), insert them at <paramref name="destination"/>.</summary>
    private static List<int> SimulateMove(IReadOnlyList<int> order, IReadOnlyList<int> sortedPositions, int destination)
    {
        var moving = sortedPositions.Select(position => order[position]).ToList();
        var rest = order.Where((_, position) => !sortedPositions.Contains(position)).ToList();
        rest.InsertRange(Math.Clamp(destination, 0, rest.Count), moving);
        return rest;
    }

    /// <summary>"2-4, 7" for pages 1, 2, 3, 6 (0-based in, 1-based out).</summary>
    internal static string FormatPageList(IReadOnlyList<int> pages)
    {
        var sorted = pages.Distinct().Order().ToList();
        var parts = new List<string>();
        for (var i = 0; i < sorted.Count; i++)
        {
            var start = sorted[i];
            while (i + 1 < sorted.Count && sorted[i + 1] == sorted[i] + 1)
            {
                i++;
            }

            parts.Add(start == sorted[i] ? $"{start + 1}" : $"{start + 1}-{sorted[i] + 1}");
        }

        return string.Join(", ", parts);
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.0} MB",
        >= 1024 => $"{bytes / 1024.0:0} KB",
        _ => Loc.F("{0} bytes", bytes),
    };

    private static string UniqueSiblingPath(string path, string label)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var name = Path.GetFileNameWithoutExtension(path);
        for (var i = 1; ; i++)
        {
            var candidate = Path.Combine(folder, i == 1 ? $"{name} ({label}).pdf" : $"{name} ({label} {i}).pdf");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }
    }
}
