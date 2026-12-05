using System.Reflection;
using System.Runtime.Loader;
using System.Security.Principal;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Core.Pdf.Ocr;

namespace Yrk.PdfStudio.Core.Tests;

[CollectionDefinition("User data environment", DisableParallelization = true)]
public sealed class UserDataEnvironmentCollection;

[Collection("User data environment")]
public sealed class UserDataLocationTests
{
    [Fact]
    public void Single_instance_names_keep_the_default_and_isolate_normalized_overrides()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var expectedDefault = "YRK.EasyPdf." + (identity.User?.Value ?? Environment.UserName);
        var firstRoot = Path.Combine(PrivateTempDirectory.Path, "profile");
        var previous = Environment.GetEnvironmentVariable(UserDataLocation.EnvironmentVariable);
        try
        {
            Assert.Equal(expectedDefault, InstanceId(null));
            var testId = InstanceId(firstRoot);
            Assert.NotEqual(expectedDefault, testId);
            Assert.Equal(testId, InstanceId(firstRoot.ToUpperInvariant().Replace('\\', '/') + "/./"));
            Assert.NotEqual(testId, InstanceId(firstRoot + "-other"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(UserDataLocation.EnvironmentVariable, previous);
        }

        static string InstanceId(string? root)
        {
            Environment.SetEnvironmentVariable(UserDataLocation.EnvironmentVariable, root);
            // Simulate fresh startup without launching the app or acquiring the live app's mutex.
            var context = new AssemblyLoadContext("Single-instance name test", isCollectible: true);
            try
            {
                var app = context.LoadFromAssemblyPath(typeof(SingleInstance).Assembly.Location);
                var type = app.GetType(typeof(SingleInstance).FullName!, throwOnError: true)!;
                return Assert.IsType<string>(type.GetField("Id", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null));
            }
            finally
            {
                context.Unload();
            }
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("relative/folder")]
    [InlineData(@"C:foo")]
    [InlineData(@"C:")]
    [InlineData(@"\folder")]
    public void Resolve_uses_the_original_root_for_missing_or_partial_paths(string? value)
    {
        var originalRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YRK", "EasyPdf");

        Assert.Equal(originalRoot, UserDataLocation.Resolve(value));
    }

    [Theory]
    [InlineData(@"C:\Test Data\YRK")]
    [InlineData(@"C:/Test Data/./YRK/")]
    [InlineData(@"\\server\share\YRK")]
    public void Resolve_trims_an_absolute_path_and_preserves_its_spelling(string root)
    {
        Assert.Equal(root, UserDataLocation.Resolve($"  {root}  "));
    }

    [Fact]
    public void Default_store_paths_are_inside_the_current_root()
    {
        var root = UserDataLocation.Root;

        Assert.Equal(Path.Combine(root, "settings.json"), AppSettings.FilePath);
        Assert.Equal(Path.Combine(root, "DigitalIDs"), new DigitalIdStore().Folder);
        Assert.Equal(Path.Combine(root, "digital-sign.json"), DigitalSignSettings.FilePath);
        Assert.Equal(Path.Combine(root, "etax.json"), ETaxSettings.DefaultPath);
        Assert.Equal(Path.Combine(root, "reader-bookmarks.json"), ReaderBookmarks.FilePath);
        Assert.Equal(Path.Combine(root, "reading-positions.json"), ReadingPositions.DefaultFilePath);
        Assert.Equal(Path.Combine(root, "recent.json"), RecentFiles.DefaultFilePath);
        Assert.Equal(Path.Combine(root, "Recovery"), RecoveryStore.Folder);
        Assert.Equal(Path.Combine(root, "Signatures"), new SignatureStore().Folder);
        Assert.Equal(Path.Combine(root, "stamps.json"), StampSettings.DefaultPath);
        Assert.Equal(Path.GetFullPath(Path.Combine(root, "TrustedCertificates")), new TrustedCertificateStore().Folder);
        Assert.Equal(root, BackupDialogSupport.DataDirectory);
        Assert.Equal(Path.Combine(root, "tessdata"), new OcrLanguageData().Folder);
    }

    [Fact]
    public void PackageIdentity_and_backup_use_the_override_without_creating_a_directory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"yrk-data-{Guid.NewGuid():N}");
        var previous = Environment.GetEnvironmentVariable(UserDataLocation.EnvironmentVariable);
        try
        {
            // A trailing separator is valid and must not bypass backup's destination link checks.
            var value = root + Path.DirectorySeparatorChar;
            Environment.SetEnvironmentVariable(UserDataLocation.EnvironmentVariable, $" {value} ");
            Assert.True(UserDataLocation.TryGetOverride(out var actual));
            Assert.Equal(value, actual);
            Assert.Equal(value, UserDataLocation.Root);

            var unpackaged = new PackageIdentity(
                (ref uint _, char[]? _) => PackageIdentity.NoPackage,
                (ref uint _, char[]? _) => throw new InvalidOperationException());
            var packaged = new PackageIdentity(
                (ref uint length, char[]? name) =>
                {
                    length = 2;
                    if (name is null) return PackageIdentity.InsufficientBuffer;
                    name[0] = 'x';
                    return 0;
                },
                (ref uint _, char[]? _) => throw new InvalidOperationException());

            Assert.Equal(value, Assert.Single(unpackaged.GetDataFolders()));
            Assert.Equal(value, Assert.Single(packaged.GetDataFolders()));
            Assert.Equal(value, BackupDialogSupport.DataDirectory);
            Assert.True(BackupDialogSupport.IsInsideData(Path.Combine(root, "example.yrkbackup")));
            Assert.False(BackupDialogSupport.IsInsideData(Path.Combine(root + "-other", "example.yrkbackup")));
            Assert.False(Directory.Exists(root));

            Environment.SetEnvironmentVariable(UserDataLocation.EnvironmentVariable, "C:foo");
            Assert.False(UserDataLocation.TryGetOverride(out _));
            Assert.Equal(UserDataLocation.Resolve(null), Assert.Single(unpackaged.GetDataFolders()));
        }
        finally
        {
            Environment.SetEnvironmentVariable(UserDataLocation.EnvironmentVariable, previous);
        }
    }

    [Fact]
    public void Application_data_folder_lookups_are_confined_to_the_allowlist()
    {
        var source = FindSourceDirectory();
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "Yrk.PdfStudio.Core/UserDataLocation.cs",
            "Yrk.PdfStudio.App/App.xaml.cs",
            "Yrk.PdfStudio.App/Services/PackageIdentity.cs",
            "Yrk.PdfStudio.App/Services/Errors/ReportRedactor.cs",
        };
        var failures = new List<string>();
        foreach (var file in SourceFiles(source))
        {
            var relative = Path.GetRelativePath(source, file).Replace('\\', '/');
            if (allowed.Contains(relative)) continue;
            var code = File.ReadAllText(file);
            if (code.Contains("SpecialFolder.LocalApplicationData", StringComparison.Ordinal)
                || code.Contains("SpecialFolder.ApplicationData", StringComparison.Ordinal))
                failures.Add(relative);
        }

        Assert.Empty(failures);
    }

    private static string FindSourceDirectory()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var source = Path.Combine(folder.FullName, "src");
            if (Directory.Exists(Path.Combine(source, "Yrk.PdfStudio.Core"))) return source;
        }
        throw new DirectoryNotFoundException("Cannot locate src for the user data path guard.");
    }

    private static IEnumerable<string> SourceFiles(string directory) =>
        Directory.EnumerateFiles(directory, "*.cs")
            .Concat(Directory.EnumerateDirectories(directory)
                .Where(path => Path.GetFileName(path) is not ("bin" or "obj"))
                .SelectMany(SourceFiles));
}
