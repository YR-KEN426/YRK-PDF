using System.IO;

namespace Yrk.PdfStudio.App.Services;

internal static class OpenFilePath
{
    internal static string FullPathOrOriginal(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            return path;
        }
    }
}
