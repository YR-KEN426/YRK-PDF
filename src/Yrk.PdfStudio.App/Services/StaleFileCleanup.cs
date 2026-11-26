using System.IO;

namespace Yrk.PdfStudio.App.Services;

internal static class StaleFileCleanup
{
    internal static bool HasReparseAncestor(string path)
    {
        var ancestors = new Stack<string>();
        for (var current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
            ancestors.Push(current);
        foreach (var current in ancestors)
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true;
        return false;
    }

    internal static void Run(string tempFolder, IEnumerable<string> saveFolders, Func<DateTime> utcNow, Action<string> log)
    {
        void Attempt(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
            { log("Stale file cleanup: " + ex); }
        }
        Attempt(() =>
        {
            var now = utcNow();
            var stagingCutoff = now.AddDays(-1);
            var saveCutoff = now.AddDays(-14);
            Visit(tempFolder, true);
            foreach (var folder in saveFolders.Distinct(StringComparer.OrdinalIgnoreCase))
                Visit(folder, false);

            void Visit(string folder, bool staging)
            {
                Attempt(() =>
                {
                    var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
                    if (full == Path.TrimEndingDirectorySeparator(Path.GetPathRoot(full)!) || HasReparseAncestor(full)) return;
                    foreach (var path in Directory.EnumerateFileSystemEntries(full))
                        Attempt(() =>
                        {
                            var attributes = File.GetAttributes(path);
                            if ((attributes & FileAttributes.ReparsePoint) != 0) return;
                            var directory = (attributes & FileAttributes.Directory) != 0;
                            var name = Path.GetFileName(path);
                            if (staging)
                            {
                                if (directory && name.StartsWith("yrk-backup-", StringComparison.Ordinal) && name.Length > 11 &&
                                    Directory.GetLastWriteTimeUtc(path) < stagingCutoff)
                                    DeleteStaging(path);
                            }
                            else if (!directory && name.StartsWith('~') &&
                                (name.EndsWith(".yrk-saving", StringComparison.Ordinal) || name.EndsWith(".yrk-writing", StringComparison.Ordinal)) &&
                                File.GetLastWriteTimeUtc(path) < saveCutoff)
                                File.Delete(path);
                        });
                });
            }
        });
    }

    // Only descendants of an app staging folder. Leave a tree containing links in place.
    private static void DeleteStaging(string folder)
    {
        if (HasReparseAncestor(folder)) return;
        foreach (var path in Directory.EnumerateFileSystemEntries(folder))
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
            if ((attributes & FileAttributes.Directory) != 0) DeleteStaging(path);
            else File.Delete(path);
        }
        if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }
}
