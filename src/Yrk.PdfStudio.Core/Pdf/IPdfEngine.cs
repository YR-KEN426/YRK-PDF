namespace Yrk.PdfStudio.Core.Pdf;

/// <summary>
/// Placement about the centre of the displayed bounds. Positive rotation is clockwise on screen;
/// opacity multiplies the artwork's existing alpha (0 = transparent, 1 = unchanged).
/// </summary>
public sealed record PlacementStyle(double RotationDegrees = 0, double Opacity = 1, YrkMark? Mark = null);

/// <summary>
/// Entry point to a PDF engine. The UI only talks to these interfaces, so the engine behind them
/// (PDFium today) can be replaced or moved into a separate process without touching the UI.
/// </summary>
public interface IPdfEngine : IDisposable
{
    /// <exception cref="PdfPasswordRequiredException">The document is encrypted and the password is missing or wrong.</exception>
    /// <exception cref="PdfException">The file is not a readable PDF.</exception>
    Task<IPdfDocument> OpenAsync(string filePath, string? password = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens <paramref name="copyPath"/>, a working copy of <paramref name="filePath"/> with changes not saved yet,
    /// as that file's document: its <see cref="IPdfDocument.FilePath"/> is <paramref name="filePath"/>.
    /// </summary>
    Task<IPdfDocument> OpenCopyAsync(string filePath, string copyPath, string? password = null, CancellationToken cancellationToken = default);

    /// <summary>Writes all pages of <paramref name="sources"/>, in order, into a new PDF.</summary>
    Task CombineAsync(IReadOnlyList<IPdfDocument> sources, string outputPath, CancellationToken cancellationToken = default);

    /// <summary>Creates a PDF with one page per image.</summary>
    Task CreateFromImagesAsync(IReadOnlyList<PdfImageInput> images, ImagesToPdfOptions options, string outputPath, CancellationToken cancellationToken = default);
}

public interface IPdfDocument : IAsyncDisposable
{
    string FilePath { get; }

    /// <summary>The exact bytes this document was opened from.</summary>
    Task<byte[]> ReadSourceBytesAsync(CancellationToken cancellationToken = default);

    /// <summary>The /Title from the document information dictionary, if any.</summary>
    string? Title { get; }

    /// <summary>The file is encrypted (with an open password, restrictions, or both).</summary>
    bool IsEncrypted { get; }

    /// <summary>The password the file was opened with (null when none was needed).</summary>
    string? OpenPassword { get; }

    /// <summary>
    /// What is allowed with the password the file was opened with: everything for unencrypted files and
    /// when it was opened with the owner password.
    /// </summary>
    Security.PdfPermissions Permissions { get; }

    /// <summary>The document as it is now (including changes made in memory), without encryption.</summary>
    Task<byte[]> SaveDecryptedAsync(CancellationToken cancellationToken = default);

    int PageCount { get; }

    IReadOnlyList<PdfPageSize> PageSizes { get; }

    Task<PdfBitmap> RenderPageAsync(
        int pageIndex,
        int pixelWidth,
        int pixelHeight,
        PdfWorkPriority priority = PdfWorkPriority.Interactive,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Renders only <paramref name="region"/> of the page as it would appear at
    /// <paramref name="pixelWidth"/> × <paramref name="pixelHeight"/> (for sharp, very high zoom).
    /// </summary>
    Task<PdfBitmap> RenderPageRegionAsync(
        int pageIndex,
        int pixelWidth,
        int pixelHeight,
        PdfPixelRegion region,
        PdfWorkPriority priority = PdfWorkPriority.Interactive,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Renders the page for a printer: only annotations marked printable (and none without
    /// <paramref name="comments"/>), no form highlighting, optionally in shades of grey. Hidden layers stay hidden.
    /// </summary>
    Task<PdfBitmap> RenderPageForPrintAsync(
        int pageIndex,
        int pixelWidth,
        int pixelHeight,
        bool grayscale,
        bool comments,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PdfBookmark>> GetBookmarksAsync(CancellationToken cancellationToken = default);

    /// <summary>The page a named destination (a link target inside the file) points to, or null when there is none.</summary>
    Task<int?> GetNamedDestinationPageAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>The page's text in content order, as PDFium extracts it (used for copy and search diagnostics).</summary>
    Task<string> GetPageTextAsync(int pageIndex, CancellationToken cancellationToken = default);

    /// <summary>The page's text with positions and styles, for export (see <see cref="Export.TextLayout"/>).</summary>
    Task<Export.PdfPageText> GetPageTextSpansAsync(int pageIndex, CancellationToken cancellationToken = default);

    /// <summary>The page's lines, filled boxes, pictures and drawings, for export (see <see cref="Export.PageLayout"/>).</summary>
    Task<Export.PdfPageGraphics> GetPageGraphicsAsync(int pageIndex, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PdfTextMatch>> FindTextAsync(
        int pageIndex,
        string query,
        PdfSearchOptions options,
        PdfWorkPriority priority = PdfWorkPriority.Background,
        CancellationToken cancellationToken = default);

    /// <summary>True when the document has an interactive (AcroForm) form.</summary>
    bool HasForm { get; }

    Task<IReadOnlyList<PdfFormField>> GetFormFieldsAsync(int pageIndex, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets field values in memory through PDFium's form engine, which also regenerates each
    /// field's appearance. Read-only fields are skipped. Call <see cref="SaveAsync"/> to persist.
    /// </summary>
    Task ApplyFormEditsAsync(IReadOnlyList<PdfFormFieldEdit> edits, CancellationToken cancellationToken = default);

    /// <summary>Draws an image into the page content (flattened) at a page-relative position.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "Retain the established interface parameter order for implementations and positional callers.")]
    Task AddImageAsync(int pageIndex, PdfImage image, NormalizedRect bounds, CancellationToken cancellationToken = default, PlacementStyle? style = null);

    /// <summary>Draws filled vector shapes into the page content, scaled to a page-relative rectangle (stays upright on rotated pages).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "Retain the established interface parameter order for implementations and positional callers.")]
    Task AddVectorAsync(int pageIndex, PdfVectorArt art, NormalizedRect bounds, CancellationToken cancellationToken = default, PlacementStyle? style = null);

    /// <summary>
    /// Lists marked groups and unmarked image occurrences. EditError explains layouts that cannot
    /// be edited safely. References belong to this document and expire on changes or saving.
    /// Signed-file edits require explicit acknowledgement in PdfItemEditOptions after a caller warning.
    /// </summary>
    Task<IReadOnlyList<PdfPageItem>> GetPageItemsAsync(int pageIndex, CancellationToken cancellationToken = default);

    /// <summary>Moves an item by a page-relative displayed delta. Untagged images are delete-only.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "Retain the established interface parameter order for implementations and positional callers.")]
    Task MovePageItemAsync(PdfPageItemRef item, NormalizedPoint delta, CancellationToken cancellationToken = default, PdfItemEditOptions? options = null);

    /// <summary>Rotates about the displayed bounds' centre; positive degrees are clockwise.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "Retain the established interface parameter order for implementations and positional callers.")]
    Task RotatePageItemAsync(PdfPageItemRef item, double degrees, CancellationToken cancellationToken = default, PdfItemEditOptions? options = null);

    /// <summary>0…1 group alpha (native edits have 8-bit precision). For legacy items 1 means the saved, already attenuated artwork.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "Retain the established interface parameter order for implementations and positional callers.")]
    Task SetPageItemOpacityAsync(PdfPageItemRef item, double opacity, CancellationToken cancellationToken = default, PdfItemEditOptions? options = null);

    /// <summary>Removes the entire marked group, or one untagged image occurrence.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "Retain the established interface parameter order for implementations and positional callers.")]
    Task RemovePageItemAsync(PdfPageItemRef item, CancellationToken cancellationToken = default, PdfItemEditOptions? options = null);

    /// <summary>
    /// Places the first page of another PDF into this page as vector content (a form XObject), scaled to a
    /// page-relative rectangle. Only <paramref name="sourceCrop"/> of that page (relative, top-left origin)
    /// is shown. Used for signatures supplied as PDF. Rotation is supported; opacity must be 1.
    /// </summary>
    /// <exception cref="NotSupportedException">The style requests opacity other than 1 for a PDF form.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "Retain the established interface parameter order for implementations and positional callers.")]
    Task AddPdfPageAsync(int pageIndex, byte[] pdf, NormalizedRect sourceCrop, NormalizedRect bounds, CancellationToken cancellationToken = default, PlacementStyle? style = null);

    /// <summary>
    /// Writes the document with all in-memory changes to <paramref name="path"/> as an incremental
    /// update (original bytes followed by the changes), which keeps existing digital signatures valid.
    /// The path must be a new file, not the document's own file.
    /// </summary>
    Task SaveAsync(string path, CancellationToken cancellationToken = default);

    // Page tools. They change the document in memory; PageCount and PageSizes reflect the result.

    /// <summary>Rotates pages clockwise by <paramref name="quarterTurns"/> × 90° (negative = counter-clockwise).</summary>
    Task RotatePagesAsync(IReadOnlyList<int> pageIndices, int quarterTurns, CancellationToken cancellationToken = default);

    /// <summary>Turns everything on the page by <paramref name="degrees"/> about its centre (positive = counter-clockwise as displayed), to straighten a tilted scan.</summary>
    Task StraightenPageAsync(int pageIndex, double degrees, CancellationToken cancellationToken = default);

    /// <summary>Shows only <paramref name="keep"/> of the page (its crop box); what lies outside stays in the file.</summary>
    Task CropPageAsync(int pageIndex, NormalizedRect keep, CancellationToken cancellationToken = default);

    /// <exception cref="PdfException">The deletion would leave the document without pages.</exception>
    Task DeletePagesAsync(IReadOnlyList<int> pageIndices, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves pages (kept in ascending order) so the first of them ends up at <paramref name="destinationIndex"/>,
    /// counted in the document after the pages are taken out.
    /// </summary>
    Task MovePagesAsync(IReadOnlyList<int> pageIndices, int destinationIndex, CancellationToken cancellationToken = default);

    /// <summary>Copies pages of another open document into this one before <paramref name="insertIndex"/>.</summary>
    Task InsertPagesAsync(IPdfDocument source, int insertIndex, IReadOnlyList<int>? sourcePageIndices = null, CancellationToken cancellationToken = default);

    /// <summary>Writes the given pages (in the given order) to a new PDF.</summary>
    Task ExtractPagesAsync(IReadOnlyList<int> pageIndices, string outputPath, CancellationToken cancellationToken = default);

    // Text selection and annotations.

    /// <summary>The characters between two points (in reading order), or null when there is no text there.</summary>
    Task<PdfTextSelection?> GetTextSelectionAsync(int pageIndex, NormalizedPoint start, NormalizedPoint endPoint, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PdfAnnotation>> GetAnnotationsAsync(int pageIndex, CancellationToken cancellationToken = default);

    /// <summary>Creates an annotation with a generated appearance. Returns its id (/NM).</summary>
    Task<string> AddAnnotationAsync(int pageIndex, PdfAnnotationSpec spec, CancellationToken cancellationToken = default);

    Task SetAnnotationContentsAsync(PdfAnnotationRef annotation, string contents, CancellationToken cancellationToken = default);

    Task SetDrawingStyleAsync(PdfAnnotationRef annotation, PdfDrawingStyle style, CancellationToken cancellationToken = default);

    Task RemoveAnnotationAsync(PdfAnnotationRef annotation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Hides an annotation as deleted, so that <see cref="RestoreAnnotationAsync"/> can bring it back exactly
    /// as it was. It stays out of the annotation list, and <see cref="PurgeDeletedAnnotationsAsync"/> takes it
    /// out of the file before saving.
    /// </summary>
    Task DeleteAnnotationAsync(PdfAnnotationRef annotation, CancellationToken cancellationToken = default);

    Task RestoreAnnotationAsync(PdfAnnotationRef annotation, CancellationToken cancellationToken = default);

    /// <summary>Removes deleted annotations for good. Returns where each one was (its page and old index).</summary>
    Task<IReadOnlyList<PdfAnnotationRef>> PurgeDeletedAnnotationsAsync(CancellationToken cancellationToken = default);

    /// <summary>Moves or resizes an annotation: its appearance is fitted to the new bounds, ink strokes follow.</summary>
    Task MoveAnnotationAsync(PdfAnnotationRef annotation, NormalizedRect bounds, CancellationToken cancellationToken = default);

    /// <summary>The line of text at a point (for editing), or null when there is no text there.</summary>
    Task<PdfTextLine?> GetTextLineAtAsync(int pageIndex, NormalizedPoint point, CancellationToken cancellationToken = default);

    /// <summary>The text whose characters lie inside an area (used to verify redaction).</summary>
    Task<string> GetTextInAreaAsync(int pageIndex, NormalizedRect area, CancellationToken cancellationToken = default);

    // Layers (optional content).

    /// <summary>The document's layers, as listed in the file (empty when it has none).</summary>
    Task<IReadOnlyList<Layers.PdfLayer>> GetLayersAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Renders with exactly these layers hidden (by <see cref="Layers.PdfLayer.Id"/>) and all others shown;
    /// null goes back to the document's own default. The document itself is not changed.
    /// </summary>
    Task SetHiddenLayersAsync(IReadOnlyCollection<string>? layerIds, CancellationToken cancellationToken = default);

    /// <summary>Drawing scales stored on a page (for measuring); empty when the page has none.</summary>
    Task<IReadOnlyList<Measure.PdfPageScale>> GetPageScalesAsync(int pageIndex, CancellationToken cancellationToken = default);

    /// <summary>
    /// Points worth snapping to when measuring: the ends of lines and curves and the middles of straight
    /// lines in the page's drawing (including forms), relative to the page as displayed.
    /// </summary>
    Task<IReadOnlyList<Measure.PdfSnapPoint>> GetSnapPointsAsync(int pageIndex, CancellationToken cancellationToken = default);
}
