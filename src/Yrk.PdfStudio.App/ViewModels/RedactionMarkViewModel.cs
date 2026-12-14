using Yrk.PdfStudio.Core.Pdf;

namespace Yrk.PdfStudio.App.ViewModels;

/// <summary>An area marked for redaction, drawn on its page in PDF points.</summary>
/// <remarks>
/// The mark belongs to a page identity, not to a page list slot: <see cref="Page"/> and <see cref="Bounds"/>
/// are placed again by the view model whenever the page list is rebuilt (rotate, delete, move, insert, undo).
/// </remarks>
public sealed class RedactionMarkViewModel(PageViewModel page, NormalizedRect bounds)
{
    public PageViewModel Page { get; private set; } = page;

    /// <summary>The area as it is shown now, in the page's current orientation.</summary>
    public NormalizedRect Bounds { get; private set; } = bounds;

    /// <summary>Page identity (see ReadingMarkPageOrder); null until the mark is first attached.</summary>
    internal int? PageId { get; set; }

    /// <summary>Which round of marks it belongs to; a mark from before the marks were cleared is never put back by an old undo step.</summary>
    internal int Epoch { get; set; }

    /// <summary>The area in the page's orientation when the cumulative turns of the page were zero.</summary>
    internal NormalizedRect BaseBounds { get; set; } = bounds;

    /// <summary>The page index at the last placement; used only if the page identities are out of step.</summary>
    internal int LastIndex { get; set; } = page.Index;

    public double Left => Bounds.X * Page.WidthPoints;

    public double Top => Bounds.Y * Page.HeightPoints;

    public double Width => Bounds.Width * Page.WidthPoints;

    public double Height => Bounds.Height * Page.HeightPoints;

    internal void Place(PageViewModel page, NormalizedRect bounds)
    {
        Page = page;
        Bounds = bounds;
        LastIndex = page.Index;
    }
}
