using System.IO;
using System.Text.Json;
using Yrk.PdfStudio.Core;

namespace Yrk.PdfStudio.App.Services;

/// <summary>A copy of a document with its unsaved changes, kept in case the program closes without saving.</summary>
/// <param name="OriginalPath">The file the changes belong to.</param>
public sealed record RecoveryEntry(string Id, string OriginalPath, string Name, DateTime SavedAt, bool ContentMayRemain = false, bool StripIllustrator = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string PdfPath => RecoveryStore.PathFor(Id, ".pdf");
}

/// <summary>
/// Recovery copies in %LOCALAPPDATA%\YRK\EasyPdf\Recovery: a PDF and a small .json about it per open document with
/// unsaved changes. They are deleted when the changes are saved or discarded, and when the program closes normally;
/// any left at the next start were cut off, and are offered back.
/// </summary>
public static class RecoveryStore
{
    internal static string PathFor(string id, string extension)
    {
        ValidateId(id);
        return Path.Combine(Folder, id + extension);
    }

    private static void ValidateId(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _) && !Guid.TryParseExact(id, "D", out _))
            throw new ArgumentException("Recovery ID must be a GUID.", nameof(id));
    }

    public static string Folder { get; set; } = Path.Combine(UserDataLocation.Root, "Recovery");

    /// <summary>The copies this run of the program wrote, deleted when it closes normally.</summary>
    private static readonly HashSet<string> Written = [];

    // A failed rewrite leaves the native incremental revision in the restored file.
    // Carry the obligation across the handoff to the tab, including a reopen before Save.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> PendingRewrites =
        new(StringComparer.OrdinalIgnoreCase);

    internal static bool NeedsIllustratorRemoval(string path) =>
        PendingRewrites.TryGetValue(Path.GetFullPath(path), out var timestamp) && File.GetLastWriteTimeUtc(path) == timestamp;

    internal static void MarkRewritten(string path) => PendingRewrites.TryRemove(Path.GetFullPath(path), out _);

    public static IReadOnlyList<RecoveryEntry> List()
    {
        if (!Directory.Exists(Folder))
        {
            return [];
        }

        var entries = new List<RecoveryEntry>();
        foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<RecoveryEntry>(File.ReadAllText(file)) is { } entry && File.Exists(entry.PdfPath)
                    && !Written.Contains(entry.Id))
                {
                    entries.Add(entry);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                // A damaged note is skipped; DeleteAllButWritten removes it with the rest.
            }
        }

        return entries.OrderByDescending(e => e.SavedAt).ToList();
    }

    /// <summary>Keeps <paramref name="pdf"/> (a finished file in the folder) as the recovery copy for <paramref name="id"/>.</summary>
    public static void Keep(string id, string pdf, string originalPath, string name, bool contentMayRemain = false, bool stripIllustrator = false)
    {
        ValidateId(id);
        Directory.CreateDirectory(Folder);
        var entry = new RecoveryEntry(id, originalPath, name, DateTime.Now, contentMayRemain, stripIllustrator);
        var note = Path.Combine(Folder, id + ".json");
        var stagedNote = note + ".tmp";
        try
        {
            File.WriteAllText(stagedNote, JsonSerializer.Serialize(entry));
            // If a crash interrupts publication, the flag must remain conservative.
            if (contentMayRemain) File.Move(stagedNote, note, overwrite: true);
            File.Move(pdf, entry.PdfPath, overwrite: true);
            if (!contentMayRemain) File.Move(stagedNote, note, overwrite: true);
            Written.Add(id);
        }
        finally { TryDelete(stagedNote); }
    }

    public static void Delete(string id)
    {
        ValidateId(id);
        TryDelete(Path.Combine(Folder, id + ".json"));
        TryDelete(Path.Combine(Folder, id + ".pdf"));
        TryDelete(Path.Combine(Folder, id + ".tmp"));
        Written.Remove(id);
    }

    /// <summary>Deletes the copies of this run (the program is closing normally: every change was saved or discarded).</summary>
    public static void DeleteWritten()
    {
        foreach (var id in Written.ToList())
        {
            Delete(id);
        }
    }

    /// <summary>Removes copies offered at start and not wanted, and any leftovers.</summary>
    public static void DeleteAllButWritten()
    {
        if (!Directory.Exists(Folder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(Folder))
        {
            if (!Written.Contains(Path.GetFileNameWithoutExtension(file)))
            {
                TryDelete(file);
            }
        }
    }

    /// <summary>
    /// Puts a recovered copy next to its original as "name (recovered).pdf" (or in Documents when that folder cannot be
    /// written) and forgets it here.
    /// </summary>
    /// <returns>Where the copy now is.</returns>
    public static string Restore(RecoveryEntry entry)
    {
        ValidateId(entry.Id);
        var name = Path.GetFileNameWithoutExtension(entry.Name);
        foreach (var folder in new[] { Path.GetDirectoryName(entry.OriginalPath), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) })
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                continue;
            }

            var target = Path.Combine(folder, Localization.Loc.F("{0} (recovered)", name) + ".pdf");
            for (var n = 2; File.Exists(target); n++)
            {
                target = Path.Combine(folder, Localization.Loc.F("{0} (recovered {1})", name, n) + ".pdf");
            }

            try
            {
                File.Copy(entry.PdfPath, target);
                if (entry.StripIllustrator) PendingRewrites[Path.GetFullPath(target)] = File.GetLastWriteTimeUtc(target);
                Delete(entry.Id);
                return target;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Try Documents.
            }
        }

        throw new IOException(Localization.Loc.T("No folder could take the recovered file."));
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
