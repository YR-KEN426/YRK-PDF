namespace Yrk.PdfStudio.Core;

/// <summary>The shared root for per-user data, with an optional override for testing.</summary>
public static class UserDataLocation
{
    public const string EnvironmentVariable = "YRK_EASYPDF_DATA_DIR";

    public static string Root => Resolve(Environment.GetEnvironmentVariable(EnvironmentVariable));

    internal static string Resolve(string? value) =>
        GetOverride(value) ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YRK", "EasyPdf");

    public static bool TryGetOverride([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? root)
    {
        root = GetOverride(Environment.GetEnvironmentVariable(EnvironmentVariable));
        return root is not null;
    }

    private static string? GetOverride(string? value)
    {
        var path = value?.Trim();
        return path is not null && Path.IsPathFullyQualified(path)
            && path.IndexOfAny(Path.GetInvalidPathChars()) < 0 ? path : null;
    }
}
