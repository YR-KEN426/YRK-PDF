using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppUpdaterCleanupTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(PrivateTempDirectory.Path, "cleanup-" + Guid.NewGuid().ToString("N"))).FullName;
    private static readonly DateTime Now = new(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc);
    private const string Id = "0123456789abcdef0123456789abcdef";

    [Fact]
    public void Cleanup_requires_exact_guid_names_and_preserves_lookalikes()
    {
        var temp = Directory.CreateDirectory(Path.Combine(_root, "temp")).FullName;
        var saves = Directory.CreateDirectory(Path.Combine(_root, "saves")).FullName;
        var kept = new List<string>();
        var removed = new List<string>();
        foreach (var (suffix, valid) in new[] { (Id, true), (Id.ToUpperInvariant(), true), ("manual", false),
            (Id[..31], false), (Id + "0", false), (Id[..31] + "g", false), (Guid.NewGuid().ToString("D"), false) })
        {
            var path = Directory.CreateDirectory(Path.Combine(temp, "yrk-backup-" + suffix)).FullName;
            Directory.SetLastWriteTimeUtc(path, Now.AddDays(-2));
            (valid ? removed : kept).Add(path);
        }
        foreach (var extension in new[] { "yrk-saving", "yrk-writing" })
        {
            foreach (var (stem, valid) in new[] { ("~เอกสาร.v1." + Id, true), ("~a." + Id.ToUpperInvariant(), true),
                ("~a", false), ("~a." + Id[..31], false), ("~a." + Id + "0", false),
                ("~a." + Id[..31] + "g", false), ("~a." + Guid.NewGuid().ToString("D"), false),
                ("prefix~a." + Id, false), ("~" + Id, true) })
            {
                var path = Path.Combine(saves, stem + "." + extension);
                File.WriteAllText(path, "test");
                File.SetLastWriteTimeUtc(path, Now.AddDays(-15));
                (valid ? removed : kept).Add(path);
            }
        }
        var logs = new List<string>();

        StaleFileCleanup.Run(temp, [saves], () => Now, logs.Add);

        Assert.All(kept, path => Assert.True(Path.Exists(path), path));
        Assert.All(removed, path => Assert.False(Path.Exists(path), path));
        Assert.Empty(logs);
    }

    [Fact]
    public void Startup_removes_only_old_exact_matches_in_supplied_folders()
    {
        var temp = Directory.CreateDirectory(Path.Combine(_root, "temp")).FullName;
        var recent = Directory.CreateDirectory(Path.Combine(_root, "recent")).FullName;
        var recovery = Directory.CreateDirectory(Path.Combine(_root, "recovery")).FullName;
        var nested = Directory.CreateDirectory(Path.Combine(recent, "nested")).FullName;
        var unrelated = Directory.CreateDirectory(Path.Combine(_root, "unrelated")).FullName;
        string FileAt(string folder, string name, int ageDays = 15)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllText(path, "keep or delete");
            File.SetLastWriteTimeUtc(path, Now.AddDays(-ageDays));
            return path;
        }
        var removed = new[] { FileAt(recent, $"~a.{Id}.yrk-saving"), FileAt(recovery, $"~a.{Id}.yrk-writing") };
        var kept = new[] {
            FileAt(recent, $"~fresh.{Id}.yrk-saving", 2), FileAt(recovery, $"~fresh.{Id}.yrk-writing", 2),
            FileAt(recent, $"~boundary.{Id}.yrk-saving", 14), FileAt(recovery, $"~boundary.{Id}.yrk-writing", 14),
            FileAt(recent, "a.yrk-saving"), FileAt(recent, "prefix~a.yrk-writing"),
            FileAt(recent, "~a.yrk-saving.bak"), FileAt(recent, "ordinary.pdf"),
            FileAt(nested, $"~a.{Id}.yrk-saving"), FileAt(unrelated, $"~a.{Id}.yrk-writing"),
            FileAt(temp, "yrk-backup-file"), FileAt(temp, $"~a.{Id}.yrk-saving") };
        var filePatternDirectory = Directory.CreateDirectory(Path.Combine(recent, "~directory.yrk-saving")).FullName;
        var child = FileAt(filePatternDirectory, "~child.yrk-writing");
        Directory.SetLastWriteTimeUtc(filePatternDirectory, Now.AddDays(-2));
        var oldStage = Directory.CreateDirectory(Path.Combine(temp, "yrk-backup-" + Id)).FullName;
        FileAt(oldStage, "staged.json");
        Directory.SetLastWriteTimeUtc(oldStage, Now.AddDays(-2));
        var freshStage = Directory.CreateDirectory(Path.Combine(temp, "yrk-backup-" + new string('1', 32))).FullName;
        Directory.SetLastWriteTimeUtc(freshStage, Now.AddHours(-1));
        var otherStage = Directory.CreateDirectory(Path.Combine(temp, "other-yrk-backup-old")).FullName;
        Directory.SetLastWriteTimeUtc(otherStage, Now.AddDays(-2));
        var logs = new List<string>();

        StaleFileCleanup.Run(temp, [recent, recovery], () => Now, logs.Add);

        Assert.All(removed, path => Assert.False(File.Exists(path)));
        Assert.All(kept, path => Assert.True(File.Exists(path), path));
        Assert.False(Directory.Exists(oldStage));
        Assert.True(Directory.Exists(freshStage));
        Assert.True(Directory.Exists(otherStage));
        Assert.True(Directory.Exists(filePatternDirectory));
        Assert.True(File.Exists(child));
        Assert.Empty(logs);
    }

    [Fact]
    public void Cleanup_logs_io_errors_and_continues_with_the_next_folder()
    {
        var path = Path.Combine(_root, $"~old.{Id}.yrk-writing");
        File.WriteAllText(path, "old");
        File.SetLastWriteTimeUtc(path, Now.AddDays(-15));
        var logs = new List<string>();
        StaleFileCleanup.Run(Path.Combine(_root, "missing"), [Path.Combine(_root, "also-missing"), _root], () => Now, logs.Add);
        Assert.False(File.Exists(path));
        Assert.Equal(2, logs.Count);
    }

    [AppLogTests.FileSymbolicLinkFact]
    public void Cleanup_never_follows_linked_roots_entries_or_staging_children()
    {
        var temp = Directory.CreateDirectory(Path.Combine(_root, "temp")).FullName;
        var recent = Directory.CreateDirectory(Path.Combine(_root, "recent")).FullName;
        var target = Directory.CreateDirectory(Path.Combine(_root, "target")).FullName;
        var protectedFile = Path.Combine(target, $"~keep.{Id}.yrk-saving");
        File.WriteAllText(protectedFile, "keep");
        File.SetLastWriteTimeUtc(protectedFile, Now.AddDays(-15));
        var rootLink = Path.Combine(_root, "root-link");
        var stageLink = Path.Combine(temp, "yrk-backup-" + Id);
        var fileLink = Path.Combine(recent, $"~link.{Id}.yrk-saving");
        var stage = Directory.CreateDirectory(Path.Combine(temp, "yrk-backup-" + new string('1', 32))).FullName;
        var childLink = Path.Combine(stage, "child");
        Directory.CreateSymbolicLink(rootLink, target);
        Directory.CreateSymbolicLink(stageLink, target);
        File.CreateSymbolicLink(fileLink, protectedFile);
        Directory.CreateSymbolicLink(childLink, target);
        Directory.SetLastWriteTimeUtc(stage, Now.AddDays(-2));
        try
        {
            StaleFileCleanup.Run(temp, [rootLink, recent], () => Now, _ => { });
            Assert.Equal("keep", File.ReadAllText(protectedFile));
            Assert.True(Directory.Exists(rootLink));
            Assert.True(Directory.Exists(stageLink));
            Assert.True(Directory.Exists(childLink));
            Assert.True(File.Exists(fileLink));
        }
        finally
        {
            File.Delete(fileLink);
            Directory.Delete(rootLink);
            Directory.Delete(stageLink);
            Directory.Delete(childLink);
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
