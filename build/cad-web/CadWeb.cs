using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Yrk.PdfStudio.Core.Pdf.Cad;

[assembly: SupportedOSPlatform("browser")]

namespace Yrk.CadWeb;

/// <summary>
/// What the web page calls. <see cref="Convert"/> comes first; the other methods read its result as flat arrays,
/// which need no JSON library.
/// </summary>
public static partial class CadWeb
{
    private static CadPdfResult? _result;

    private static CadPdfResult Result => _result ?? throw new InvalidOperationException("Convert first.");

    public static void Main()
    {
    }

    /// <param name="name">The file name. Its extension selects the reader, and it becomes the title of the PDF.</param>
    /// <returns>The PDF without the texts of the drawing.</returns>
    [JSExport]
    internal static byte[] Convert(byte[] data, string name)
    {
        _result = null;
        // A file in the memory of this page: there is no disk here.
        var path = Path.Combine(Path.GetTempPath(), Path.GetFileName(name));
        File.WriteAllBytes(path, data);
        try
        {
            _result = CadToPdf.Convert(path);
        }
        finally
        {
            File.Delete(path);
        }

        return _result.Pdf;
    }

    /// <summary>Three for each text: what it says, its font file and its layer.</summary>
    [JSExport]
    internal static string[] TextStrings() => [.. Result.Texts.SelectMany(t => new[] { t.Text, t.FontFile, t.LayerId })];

    /// <summary>Eleven for each text: page, x, y, height, rotation, width factor, alignment, vertical anchor, red, green, blue.</summary>
    [JSExport]
    internal static double[] TextNumbers() =>
        [.. Result.Texts.SelectMany(t => new[]
        {
            t.PageIndex, t.X, t.Y, t.Height, t.Rotation, t.WidthFactor, t.HorizontalAlign, (double)t.Vertical, t.Color.R, t.Color.G, t.Color.B,
        })];

    [JSExport]
    internal static string[] PageNames() => [.. Result.Pages.Select(p => p.Name)];

    /// <summary>Kinds of objects that were not drawn, with counts.</summary>
    [JSExport]
    internal static string[] Warnings() => [.. Result.Warnings];

    /// <summary>False when the drawing does not say its unit, so its scale is a guess.</summary>
    [JSExport]
    internal static bool UnitsKnown() => Result.UnitsKnown;
}
