namespace Yrk.PdfStudio.Core.Pdf.Signatures;

/// <summary>
/// Suggested names for signed copies. The suffix follows the app language (B-050), so a file may already carry
/// the suffix of either language: both are recognised, whichever language is in use now.
/// </summary>
public static class SignedFileName
{
    public const string SignedSuffix = " (signed)";
    public const string ThaiSignedSuffix = " (ลงนามแล้ว)";
    public const string BeforeSigningSuffix = " (before signing)";

    private static readonly string[] KnownSignedSuffixes = [SignedSuffix, ThaiSignedSuffix];

    public static string Suggest(string path, string signedSuffix = SignedSuffix)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (TrailingSignedSuffix(name) is null)
        {
            name += signedSuffix;
        }

        return name + ".pdf";
    }

    public static string SuggestBeforeSigning(string path, string beforeSigningSuffix = BeforeSigningSuffix)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (TrailingSignedSuffix(name) is { } suffix)
        {
            name = name[..^suffix.Length];
        }

        return name + beforeSigningSuffix + ".pdf";
    }

    private static string? TrailingSignedSuffix(string name) =>
        KnownSignedSuffixes.FirstOrDefault(s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase));
}
