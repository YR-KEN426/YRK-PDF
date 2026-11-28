using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.Services.Backup;
using Yrk.PdfStudio.Core.Security;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class BackupCoordinatorMutationTests : IDisposable
{
    private const string Password = "round-three-password";
    private readonly string _root = Directory.CreateDirectory(Path.Combine(PrivateTempDirectory.Path, "backup-round3-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly List<string> _junctions = [];
    private string Source => Path.Combine(_root, "source");
    private string Data => Path.Combine(_root, "data");
    private string Temp => Path.Combine(_root, "temp");
    private string Archive => Path.Combine(_root, "input.yrkbackup");
    private static BackupManifest Manifest => new("test", DateTimeOffset.UtcNow, []);
    private static BackupImportResult Result => new(Manifest, new Dictionary<string, string>());

    public void Dispose()
    {
        foreach (var junction in _junctions.AsEnumerable().Reverse()) Directory.Delete(junction);
        Directory.Delete(_root, recursive: true);
    }

    private static void Put(string root, string name, byte[] bytes)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private void Input(bool empty = false)
    {
        Directory.CreateDirectory(Source);
        if (!empty) Put(Source, "settings.json", "{}"u8.ToArray());
        new BackupWriter().Write(Archive, Source, Password, "input");
    }

    private void Junction(string path, string target)
    {
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("/c");
        start.ArgumentList.Add("mklink");
        start.ArgumentList.Add("/J");
        start.ArgumentList.Add(path);
        start.ArgumentList.Add(target);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, output);
        _junctions.Add(path);
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(BackupFormat.HeaderBytes + BackupFormat.TagBytes + 22)]
    [InlineData(BackupFormat.HeaderBytes + BackupFormat.TagBytes + 23)]
    [InlineData(BackupFormat.MaxBackupFileBytes)]
    [InlineData(BackupFormat.MaxBackupFileBytes + 1)]
    public void Invalid_safety_snapshot_stops_import_and_leaves_flag_false(int length)
    {
        Input();
        Put(Data, "settings.json", "current"u8.ToArray());
        var writes = 0;
        var imports = 0;
        var coordinator = new BackupImportCoordinator(write: (path, data, password, version) =>
        {
            writes++;
            Assert.Equal(Data, data);
            Assert.True(password.SequenceEqual(Password));
            Assert.Equal("snapshot-version", version);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (length >= 0)
            {
                using var file = File.Create(path);
                file.SetLength(length);
            }
            return Manifest;
        }, import: (_, _, _, _, _) => { imports++; return Result; });
        var error = Assert.Throws<IOException>(() => coordinator.Import(Archive, Data, Temp, Password, true, "snapshot-version"));
        Assert.Equal(Loc.T(BackupImportCoordinator.SafetyError), error.Message);
        Assert.Null(error.InnerException);
        Assert.Equal(1, writes);
        Assert.Equal(0, imports);
        Assert.False(coordinator.SafetyBackupCreated);
        Assert.Equal("current", File.ReadAllText(Path.Combine(Data, "settings.json")));
    }

    [Fact]
    public void Valid_injected_snapshots_have_canonical_unique_names_and_import_after_authentication()
    {
        Input();
        Put(Data, "settings.json", """{"Language":"en"}"""u8.ToArray());
        var paths = new List<string>();
        var imports = 0;
        var expected = Result;
        var coordinator = new BackupImportCoordinator(write: (path, data, password, version) =>
        {
            Assert.Equal(Path.Combine(Data, "Backups"), Path.GetDirectoryName(path));
            Assert.Matches(@"^before-import-\d{8}-\d{6}-\d{7}-[0-9a-f]{32}\.yrkbackup$", Path.GetFileName(path));
            paths.Add(path);
            return new BackupWriter().Write(path, data, password, version);
        }, import: (path, data, temp, password, replace) =>
        {
            imports++;
            Assert.Single(BackupReader.Inspect(paths[^1], password, checkLinks: true).Files);
            Assert.Equal(Archive, path);
            Assert.Equal(Data, data);
            Assert.Equal(Temp, temp);
            Assert.True(password.SequenceEqual(Password));
            Assert.True(replace);
            return expected;
        });
        for (var i = 0; i < 2; i++)
        {
            Assert.Same(expected, coordinator.Import(Archive, Data, Temp, Password, true, "snapshot"));
            Assert.True(coordinator.SafetyBackupCreated);
        }
        Assert.Equal(2, imports);
        Assert.Equal(2, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(paths, path => Assert.True(File.Exists(path)));
    }

    [Theory]
    [InlineData("data-file")]
    [InlineData("data-junction")]
    [InlineData("backups-junction")]
    [InlineData("write-junction")]
    public void Coordinator_rejects_files_and_links_before_import(string fault)
    {
        Input();
        var outside = Path.Combine(_root, "outside");
        if (fault == "data-file") File.WriteAllText(Data, "keep");
        else if (fault == "data-junction") Junction(Data, outside);
        else Put(Data, "settings.json", "{}"u8.ToArray());
        if (fault == "backups-junction") Junction(Path.Combine(Data, "Backups"), outside);
        var writes = 0;
        var imports = 0;
        var coordinator = new BackupImportCoordinator(write: (path, _, _, _) =>
        {
            writes++;
            Assert.Equal("write-junction", fault);
            File.Copy(Archive, Path.Combine(Directory.CreateDirectory(outside).FullName, Path.GetFileName(path)));
            Junction(Path.GetDirectoryName(path)!, outside);
            return Manifest;
        }, import: (_, _, _, _, _) => { imports++; return Result; });
        var error = Assert.Throws<IOException>(() => coordinator.Import(Archive, Data, Temp, Password, false, "test"));
        Assert.Equal(Loc.T(BackupImportCoordinator.SafetyError), error.Message);
        Assert.False(coordinator.SafetyBackupCreated);
        Assert.Equal(0, imports);
        Assert.Equal(fault == "write-junction" ? 1 : 0, writes);
    }

    private sealed class Protection(Func<byte[], byte[]> unprotect) : IBackupSignatureProtection
    {
        public byte[] Unprotect(byte[] stored) => unprotect(stored);
        public byte[] Protect(byte[] portable) => portable.ToArray();
    }

    [Fact]
    public void Default_write_delegate_checks_destination_links_created_during_export()
    {
        Input();
        Put(Data, "Signatures/0123456789abcdef0123456789abcdef.yrksig", [1]);
        var outside = Path.Combine(_root, "outside");
        var unprotects = 0;
        var writer = new BackupWriter(new Protection(_ =>
        {
            unprotects++;
            Junction(Path.Combine(Data, "Backups"), outside);
            return [1, 2, 3];
        }));
        var imports = 0;
        var coordinator = new BackupImportCoordinator(writer: writer, import: (_, _, _, _, _) => { imports++; return Result; });
        Assert.Throws<IOException>(() => coordinator.Import(Archive, Data, Temp, Password, false, "test"));
        Assert.Equal(1, unprotects);
        Assert.Equal(0, imports);
        Assert.False(coordinator.SafetyBackupCreated);
        // If the default delegate passes false, AtomicWrite creates a file through the junction
        // before the coordinator's subsequent link check can reject it.
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
    }

    [Theory]
    [InlineData("writer-root")]
    [InlineData("writer-folder")]
    [InlineData("writer-sidecar")]
    [InlineData("reader-root")]
    [InlineData("reader-sidecar")]
    public void Writer_and_reader_reject_reparse_roots_folders_and_shape_sidecars(string fault)
    {
        Input(empty: fault == "reader-root");
        var outside = Path.Combine(_root, "outside");
        if (fault.StartsWith("writer", StringComparison.Ordinal))
        {
            var root = Path.Combine(_root, "export");
            if (fault == "writer-root") Junction(root, outside);
            else if (fault == "writer-folder") Junction(Path.Combine(root, "DigitalIDs"), outside);
            else
            {
                Put(root, "stamps.json", "{\"MyStamps\":[],\"Last\":null}"u8.ToArray());
                Junction(StampSettings.ShapesPath(Path.Combine(root, "stamps.json")), outside);
            }
            var path = Path.Combine(_root, "rejected.yrkbackup");
            var error = Assert.Throws<IOException>(() => new BackupWriter().Write(path, root, Password, "test"));
            Assert.Equal(Loc.T(BackupFormat.WriteError), error.Message);
            Assert.False(File.Exists(path));
        }
        else
        {
            if (fault == "reader-root") Junction(Data, outside);
            else
            {
                File.Delete(Archive);
                Put(Source, "stamps.json", "{\"MyStamps\":[],\"Last\":null}"u8.ToArray());
                new BackupWriter().Write(Archive, Source, Password, "test");
                Junction(StampSettings.ShapesPath(Path.Combine(Data, "stamps.json")), outside);
            }
            Assert.Throws<InvalidDataException>(() => new BackupReader().Import(Archive, Data, Temp, Password, true));
            Assert.False(File.Exists(Path.Combine(Data, "settings.json")));
        }
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
    }

    [Fact]
    public void Empty_archive_still_rejects_data_that_is_a_file()
    {
        Input(empty: true);
        File.WriteAllText(Data, "keep");
        Assert.Throws<InvalidDataException>(() => new BackupReader().Import(Archive, Data, Temp, Password));
        Assert.Equal("keep", File.ReadAllText(Data));
        Assert.False(Directory.Exists(Temp));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reader_rejects_destination_parent_files_and_shape_directories_during_prepare(bool shapes)
    {
        if (shapes)
        {
            Put(Source, "stamps.json", "{\"MyStamps\":[],\"Last\":null}"u8.ToArray());
            Directory.CreateDirectory(StampSettings.ShapesPath(Path.Combine(Data, "stamps.json")));
        }
        else
        {
            Put(Source, "DigitalIDs/id.pfx", [1]);
            Put(Data, "DigitalIDs", [9]);
        }
        new BackupWriter().Write(Archive, Source, Password, "test");
        var error = Assert.Throws<InvalidDataException>(() => new BackupReader().Import(Archive, Data, Temp, Password, true));
        Assert.Equal(Loc.T(BackupFormat.ReadError), error.Message);
        Assert.Empty(Directory.Exists(Temp) ? Directory.EnumerateFileSystemEntries(Temp) : []);
        Assert.False(File.Exists(Path.Combine(Data, "stamps.json")));
        if (!shapes) Assert.Equal(new byte[] { 9 }, File.ReadAllBytes(Path.Combine(Data, "DigitalIDs")));
    }

    [Fact]
    public void Bookmarks_are_selected_as_settings_and_existing_bookmarks_require_replace()
    {
        Put(Source, "reader-bookmarks.json", "incoming"u8.ToArray());
        new BackupWriter().Write(Archive, Source, Password, "test", BackupSelection.Settings);
        Assert.Equal("reader-bookmarks.json", Assert.Single(BackupReader.Inspect(Archive, Password).Files).Path);
        Put(Data, "reader-bookmarks.json", "existing"u8.ToArray());
        Assert.Empty(new BackupReader().Import(Archive, Data, Temp, Password).ImportedPaths);
        Assert.Equal("existing", File.ReadAllText(Path.Combine(Data, "reader-bookmarks.json")));
        Assert.Single(new BackupReader().Import(Archive, Data, Temp, Password, true).ImportedPaths);
        Assert.Equal("incoming", File.ReadAllText(Path.Combine(Data, "reader-bookmarks.json")));
        var excluded = Path.Combine(_root, "excluded.yrkbackup");
        Assert.Empty(new BackupWriter().Write(excluded, Source, Password, "test", BackupSelection.TrustedCertificates).Files);
    }

    [Theory]
    [InlineData(BackupFormat.MaxFileBytes)]
    [InlineData(BackupFormat.MaxFileBytes + 1)]
    public void Writer_bounds_portable_signature_after_unprotection(int length)
    {
        Put(Source, "Signatures/0123456789abcdef0123456789abcdef.yrksig", [1]);
        var writer = new BackupWriter(new Protection(_ => new byte[length]));
        if (length == BackupFormat.MaxFileBytes)
        {
            Assert.Equal(length, Assert.Single(writer.Write(Archive, Source, Password, "test").Files).Size);
            Assert.Equal(length, Assert.Single(BackupReader.Inspect(Archive, Password).Files).Size);
        }
        else
        {
            Assert.Throws<IOException>(() => writer.Write(Archive, Source, Password, "test"));
            Assert.False(File.Exists(Archive));
        }
    }

    [Theory]
    [InlineData((int)FileAttributes.Directory)]
    [InlineData((int)FileAttributes.ReparsePoint)]
    public void Reader_rejects_each_windows_special_entry_attribute(int attributes)
    {
        using var zipBytes = new MemoryStream();
        using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, true))
        {
            var entry = zip.CreateEntry("manifest.json");
            entry.ExternalAttributes = attributes;
            using var output = entry.Open();
            output.Write(JsonSerializer.SerializeToUtf8Bytes(Manifest, BackupFormat.Json));
        }
        Encrypt(zipBytes.ToArray());
        Assert.Throws<InvalidDataException>(() => BackupReader.Inspect(Archive, Password));
        Assert.Throws<InvalidDataException>(() => new BackupReader().Import(Archive, Data, Temp, Password));
        Assert.False(Directory.Exists(Data));
    }

    private void Encrypt(byte[] plain)
    {
        var header = BackupFormat.Header();
        var key = BackupFormat.Key(Password, header);
        try
        {
            var encrypted = new byte[BackupFormat.HeaderBytes + plain.Length + BackupFormat.TagBytes];
            header.CopyTo(encrypted, 0);
            using var aes = new AesGcm(key, BackupFormat.TagBytes);
            aes.Encrypt(header.AsSpan(7 + BackupFormat.SaltBytes, BackupFormat.NonceBytes), plain,
                encrypted.AsSpan(BackupFormat.HeaderBytes, plain.Length), encrypted.AsSpan(encrypted.Length - BackupFormat.TagBytes), header);
            File.WriteAllBytes(Archive, encrypted);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private const string PackageId = "YRK.EasyPdf";
    private static VelopackAsset Asset => new() { PackageId = PackageId, Version = SemanticVersion.Parse("1.1.0"), FileName = "YRK.EasyPdf-1.1.0-full.nupkg", Type = VelopackAssetType.Full };
    private sealed class UpdateSource : IUpdateSource
    {
        public Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null) => Task.FromResult(new VelopackAssetFeed { Assets = [] });
        public Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken) => Task.CompletedTask;
    }

    [Theory]
    [InlineData(false, "asset", "Invalid update package identity or file name.")]
    [InlineData(true, "asset", "Invalid update package identity or file name.")]
    [InlineData(false, "cancel", null)]
    [InlineData(true, "cancel", null)]
    [InlineData(false, "key", "This copy has no update key.")]
    [InlineData(true, "key", "This copy has no update key.")]
    [InlineData(true, "cache", "Update rejected by full-file signature verification.")]
    [InlineData(false, "oversize", "Update signature exceeds 4 KB.")]
    [InlineData(false, "mismatch", "The full-file signature does not match.")]
    public async Task Update_rejection_preserves_exact_cause_and_never_accepts_package(bool cached, string fault, string? message)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var asset = fault == "asset" ? Asset with { PackageId = "Other" } : Asset;
        var path = Path.Combine(_root, Asset.FileName);
        File.WriteAllText(path, "untrusted");
        asset = asset with { Size = new FileInfo(path).Length };
        var reads = 0;
        // A valid signature isolates the asset and cancellation guards from later rejection.
        var signature = UpdateSignature.Sign(key, asset.PackageId, asset.Version.ToString(), asset.FileName, UpdateSignature.Sha256Hex(path));
        var source = new VerifiedUpdateSource(new UpdateSource(), PackageId, fault == "key" ? " " : key.ExportSubjectPublicKeyInfoPem(), (_, _, _) =>
        {
            reads++;
            return Task.FromResult(fault == "oversize" ? new string('x', 4097) : fault == "mismatch" ? "invalid" : signature);
        });
        using var cancel = new CancellationTokenSource();
        if (fault == "cancel") cancel.Cancel();
        var error = await Assert.ThrowsAsync<UpdateVerificationException>(() => cached
            ? source.VerifyCachedAsync(asset, path, cancel.Token) : source.VerifyFileAsync(asset, path, cancel.Token));
        Assert.Equal("Update rejected by full-file signature verification.", error.Message);
        Assert.False(error.DeleteFailed);
        if (fault == "cancel") Assert.Equal(cancel.Token, Assert.IsType<OperationCanceledException>(error.InnerException).CancellationToken);
        else Assert.Equal(message, Assert.IsType<InvalidDataException>(error.InnerException).Message);
        Assert.False(File.Exists(path));
        Assert.Equal(fault is "oversize" or "mismatch" ? 1 : 0, reads);
        // Recreating the bytes cannot make a rejected attempt populate the authenticated cache.
        File.WriteAllText(path, "untrusted");
        var uncached = await Assert.ThrowsAsync<UpdateVerificationException>(() => source.VerifyCachedAsync(Asset, path, CancellationToken.None));
        Assert.False(File.Exists(path));
        Assert.IsType<InvalidDataException>(uncached.InnerException);
    }

    [Fact]
    public void Update_argument_errors_include_the_specific_message_and_parameter()
    {
        var id = Assert.Throws<ArgumentException>(() => new VerifiedUpdateSource(new UpdateSource(), "bad..id", null, _root));
        Assert.Equal("packageId", id.ParamName);
        Assert.Equal(new ArgumentException("Invalid update package id.", "packageId").Message, id.Message);
        var feed = Assert.Throws<ArgumentException>(() => VerifiedUpdateSource.IsWebFeed("http://example.test/feed"));
        Assert.Equal("feedBase", feed.ParamName);
        Assert.Equal(new ArgumentException("Web update feeds must use HTTPS.", "feedBase").Message, feed.Message);
    }
}
