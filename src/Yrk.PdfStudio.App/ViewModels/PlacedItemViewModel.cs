using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Yrk.PdfStudio.Core.Pdf;

namespace Yrk.PdfStudio.App.ViewModels;

public enum PlacedItemKind
{
    Signature,
    Stamp,
    Text,
    Picture,
}

/// <summary>
/// Something the user added to a page (signature, stamp, text or picture). It stays an overlay that can be
/// moved, resized and undone until the document is saved, when it is drawn into the page.
/// Geometry is in PDF points of the displayed page; <see cref="Bounds"/> is the page-relative,
/// unrotated rectangle. Rotation is clockwise on screen about that rectangle's centre.
/// </summary>
public sealed class PlacedItemViewModel : ObservableObject
{
    public const double MinimumSize = 8;

    private NormalizedRect _bounds;
    private string _text;
    private bool _isSelected;
    private bool _isEditing;
    private TextStyle _style;
    private double _rotation;
    private double _opacity = 1;
    private bool _isRotating;

    private PlacedItemViewModel(int pageIndex, PlacedItemKind kind, double pageWidth, double pageHeight, BitmapSource? image, string text, TextStyle style)
    {
        PageIndex = pageIndex;
        Kind = kind;
        PageWidth = pageWidth;
        PageHeight = pageHeight;
        Image = image;
        _text = text;
        _style = style;
    }

    public int PageIndex { get; }

    public PlacedItemKind Kind { get; }

    /// <summary>Stable for this placement, including its stamp frame and every line of its words.</summary>
    internal Guid MarkGroup { get; } = Guid.NewGuid();

    public bool IsText => Kind == PlacedItemKind.Text;

    public bool IsImage => Kind != PlacedItemKind.Text;

    public bool ShowTextPreview => IsText && !_isEditing;
    private bool IsAmountWords { get; init; }
    public double TextEditorMaxWidth => IsAmountWords ? Width : double.PositiveInfinity;

    public bool ShowResizeHandle => IsImage && _isSelected && !IsSaved;

    public bool ShowRotationHandle => _isSelected && CanTransform;

    public bool CanTransform => SavedItem is { HasYrkMark: true, EditError: null, OpacityMode: not PdfItemOpacityMode.DeleteOnly } || !IsSaved && IsImage;
    public bool CanMove => !IsSaved || CanTransform;

    public bool CanAdjustOpacity => CanTransform && Art?.Kind != Services.SignatureArtKind.Pdf;

    public PdfPageItem? SavedItem { get; private init; }
    public bool IsSaved => SavedItem is not null;
    public string? OpacityNote => SavedItem?.OpacityMode == PdfItemOpacityMode.FadeOnly
        ? Loc.T("This item has its opacity saved already; it can only be made fainter.") : null;

    internal void RefreshLanguage() => OnPropertyChanged(nameof(OpacityNote));

    public double Rotation
    {
        get => _rotation;
        set
        {
            if (!double.IsFinite(value)) return;
            if (SetProperty(ref _rotation, ((value % 360) + 360) % 360)) OnPropertyChanged(nameof(UprightAngle));
        }
    }

    /// <summary>Undoes <see cref="Rotation"/> for the item's buttons and labels, so they always read upright.</summary>
    public double UprightAngle => -_rotation;

    public double Opacity
    {
        get => _opacity;
        set
        {
            if (!double.IsFinite(value)) return;
            SetProperty(ref _opacity, Art?.Kind == Services.SignatureArtKind.Pdf ? 1 : Math.Clamp(value, 0.1, 1));
        }
    }

    public bool IsRotating
    {
        get => _isRotating;
        set => SetProperty(ref _isRotating, value);
    }

    public double PageWidth { get; }

    public double PageHeight { get; }

    /// <summary>Signature or stamp artwork as shown on screen (straight-alpha BGRA). Null for text.</summary>
    public BitmapSource? Image { get; }

    /// <summary>Text items: font, size (points), bold, italic and colour, chosen on the font bar.</summary>
    public TextStyle Style
    {
        get => _style;
        set
        {
            if (SetProperty(ref _style, value))
            {
                OnPropertyChanged(nameof(FontSize));
                OnPropertyChanged(nameof(FontFamily));
                OnPropertyChanged(nameof(FontWeight));
                OnPropertyChanged(nameof(FontStyle));
                OnPropertyChanged(nameof(Foreground));
            }
        }
    }

    public double FontSize => _style.FontSize;

    public FontFamily FontFamily => _style.FontFamily;

    public System.Windows.FontWeight FontWeight => _style.Weight;

    public System.Windows.FontStyle FontStyle => _style.Style;

    public Brush Foreground => new SolidColorBrush(_style.Color);

    public NormalizedRect Bounds
    {
        get => _bounds;
        set
        {
            if (SetProperty(ref _bounds, value))
            {
                OnPropertyChanged(nameof(Left));
                OnPropertyChanged(nameof(Top));
                OnPropertyChanged(nameof(Width));
                OnPropertyChanged(nameof(Height));
                if (IsAmountWords) OnPropertyChanged(nameof(TextEditorMaxWidth));
            }
        }
    }

    public double Left => _bounds.X * PageWidth;

    public double Top => _bounds.Y * PageHeight;

    public double Width => _bounds.Width * PageWidth;

    public double Height => _bounds.Height * PageHeight;

    /// <summary>Width / height of the artwork, kept when resizing images.</summary>
    public double AspectRatio => Art?.AspectRatio ?? (Image is null ? 0 : (double)Image.PixelWidth / Image.PixelHeight);

    /// <summary>A signature's artwork for the PDF; null for stamps and text.</summary>
    public Services.SignatureArt? Art { get; private init; }

    /// <summary>A stamp whose words are saved as real text over its frame; null for other items.</summary>
    public Imaging.RenderedStamp? Stamp { get; private init; }

    /// <summary>The stamp's frame is already in the page; its words are written when the file is saved.</summary>
    public bool FrameCommitted { get; set; }

    /// <summary>The stamp has words to write as real text.</summary>
    public bool HasStampText => Stamp is { Frame: not null, Lines.Count: > 0 };

    public string Text
    {
        get => _text;
        set => SetProperty(ref _text, value ?? string.Empty);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(ShowResizeHandle));
                OnPropertyChanged(nameof(ShowRotationHandle));
            }
        }
    }

    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            if (SetProperty(ref _isEditing, value))
            {
                OnPropertyChanged(nameof(ShowTextPreview));
            }
        }
    }

    /// <param name="art">For signatures: what is written into the PDF (vectors, a PDF page or the image).</param>
    /// <param name="stamp">For stamps: the frame and the words to save as real text.</param>
    public static PlacedItemViewModel CreateImage(
        int pageIndex, PlacedItemKind kind, double pageWidth, double pageHeight, BitmapSource image, Services.SignatureArt? art = null, Imaging.RenderedStamp? stamp = null) =>
        new(pageIndex, kind, pageWidth, pageHeight, image, string.Empty, TextStyle.Default) { Art = art, Stamp = stamp };

    public static PlacedItemViewModel CreateText(int pageIndex, double pageWidth, double pageHeight, TextStyle style, bool isAmountWords = false) =>
        new(pageIndex, PlacedItemKind.Text, pageWidth, pageHeight, null, string.Empty, style) { IsAmountWords = isAmountWords };

    public static PlacedItemViewModel CreateSaved(PdfPageItem item, double pageWidth, double pageHeight) =>
        new(item.Reference.PageIndex, PlacedItemKind.Picture, pageWidth, pageHeight, null, string.Empty, TextStyle.Default)
        { SavedItem = item, Bounds = item.Bounds, _opacity = item.Opacity };

    /// <summary>Converts a rectangle in page points to page-relative bounds, kept inside the page.</summary>
    public NormalizedRect ToBounds(double left, double top, double width, double height)
    {
        if (Rotation % 360 != 0)
        {
            // Keep the whole rotated item on the page, as the saved PDF clips at the page edge.
            // Too big for the page: shrink both sides alike so the aspect ratio stays.
            var angle = Rotation * Math.PI / 180;
            double cos = Math.Abs(Math.Cos(angle)), sin = Math.Abs(Math.Sin(angle));
            width = Math.Max(width, MinimumSize);
            height = Math.Max(height, MinimumSize);
            double centreX = left + width / 2, centreY = top + height / 2;
            double halfX = (cos * width + sin * height) / 2, halfY = (sin * width + cos * height) / 2;
            var scale = Math.Min(1, Math.Min(PageWidth / (2 * halfX), PageHeight / (2 * halfY)));
            width *= scale; height *= scale; halfX *= scale; halfY *= scale;
            centreX = Math.Clamp(centreX, halfX, PageWidth - halfX);
            centreY = Math.Clamp(centreY, halfY, PageHeight - halfY);
            return new NormalizedRect((centreX - width / 2) / PageWidth, (centreY - height / 2) / PageHeight, width / PageWidth, height / PageHeight);
        }

        width = Math.Clamp(width, MinimumSize, PageWidth);
        height = Math.Clamp(height, MinimumSize, PageHeight);
        left = Math.Clamp(left, 0, PageWidth - width);
        top = Math.Clamp(top, 0, PageHeight - height);
        return new NormalizedRect(left / PageWidth, top / PageHeight, width / PageWidth, height / PageHeight);
    }
}
