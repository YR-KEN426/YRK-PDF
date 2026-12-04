using System.IO;
using System.Text.RegularExpressions;

namespace Yrk.PdfStudio.App.Services;

internal static class StaleFileCleanup
{
    private const RegexOptions NameOptions = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private static readonly Regex BackupName = new(@"\Ayrk-backup-[0-9a-fA-F]{32}\z", NameOptions);
    private static readonly Regex SaveName = new(@"\A~(?:.+\.)?[0-9a-fA-F]{32}\.yrk-(?:saving|writing)\z", NameOptions);

    internal static bool HasReparseAncestor(string path)
    {
        var ancestors = new Stack<string>();
        for (var current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
            ancestors.Push(current);
        foreach (var current in ancestors)
        {
            if ((GetAttributesIfPresent(current) & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                return true;
        }
        return false;
    }

    private static FileAttributes? GetAttributesIfPresent(string path)
    {
        try { return File.GetAttributes(path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    internal static void Run(string tempFolder, string recoveryFolder, Func<DateTime> utcNow, Action<string> log)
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
            Visit(recoveryFolder, false);

            void Visit(string folder, bool staging)
            {
                Attempt(() =>
                {
                    var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
                    if (full == Path.TrimEndingDirectorySeparator(Path.GetPathRoot(full)!) || HasReparseAncestor(full)) return;
                    if (GetAttributesIfPresent(full) is not { } folderAttributes || (folderAttributes & FileAttributes.ReparsePoint) != 0) return;
                    foreach (var path in Directory.EnumerateFileSystemEntries(full))
                        Attempt(() =>
                        {
                            var attributes = File.GetAttributes(path);
                            if ((attributes & FileAttributes.ReparsePoint) != 0) return;
                            var directory = (attributes & FileAttributes.Directory) != 0;
                            var name = Path.GetFileName(path);
                            if (staging)
                            {
                                if (directory && BackupName.IsMatch(name) &&
                                    Directory.GetLastWriteTimeUtc(path) < stagingCutoff)
                                    DeleteStaging(path);
                            }
                            else if (!directory && SaveName.IsMatch(name) &&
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
