using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppUpdaterCleanupTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(PrivateTempDirectory.Path, "cleanup-" + Guid.NewGuid().ToString("N"))).FullName;
    private static readonly DateTime Now = new(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc);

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
        var removed = new[] { FileAt(recent, "~a.yrk-saving"), FileAt(recovery, "~a.yrk-writing") };
        var kept = new[] {
            FileAt(recent, "~fresh.yrk-saving", 2), FileAt(recovery, "~fresh.yrk-writing", 2),
            FileAt(recent, "~boundary.yrk-saving", 14), FileAt(recovery, "~boundary.yrk-writing", 14),
            FileAt(recent, "a.yrk-saving"), FileAt(recent, "prefix~a.yrk-writing"),
            FileAt(recent, "~a.yrk-saving.bak"), FileAt(recent, "ordinary.pdf"),
            FileAt(nested, "~a.yrk-saving"), FileAt(unrelated, "~a.yrk-writing"),
            FileAt(temp, "yrk-backup-file"), FileAt(temp, "~a.yrk-saving") };
        var filePatternDirectory = Directory.CreateDirectory(Path.Combine(recent, "~directory.yrk-saving")).FullName;
        var child = FileAt(filePatternDirectory, "~child.yrk-writing");
        Directory.SetLastWriteTimeUtc(filePatternDirectory, Now.AddDays(-2));
        var oldStage = Directory.CreateDirectory(Path.Combine(temp, "yrk-backup-old")).FullName;
        FileAt(oldStage, "staged.json");
        Directory.SetLastWriteTimeUtc(oldStage, Now.AddDays(-2));
        var freshStage = Directory.CreateDirectory(Path.Combine(temp, "yrk-backup-fresh")).FullName;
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
        var path = Path.Combine(_root, "~old.yrk-writing");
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
        var protectedFile = Path.Combine(target, "~keep.yrk-saving");
        File.WriteAllText(protectedFile, "keep");
        File.SetLastWriteTimeUtc(protectedFile, Now.AddDays(-15));
        var rootLink = Path.Combine(_root, "root-link");
        var stageLink = Path.Combine(temp, "yrk-backup-link");
        var fileLink = Path.Combine(recent, "~link.yrk-saving");
        var stage = Directory.CreateDirectory(Path.Combine(temp, "yrk-backup-real")).FullName;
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
