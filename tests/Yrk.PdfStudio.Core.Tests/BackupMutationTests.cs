using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.Services.Backup;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class BackupMutationTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(PrivateTempDirectory.Path, "backup-mutation-" + Guid.NewGuid().ToString("N"))).FullName;
    private const string Password = "mutation-test-กขค";
    private string Source => Path.Combine(_root, "source");
    private string Target => Path.Combine(_root, "target");
    private string Temp => Path.Combine(_root, "temp");
    private string Archive => Path.Combine(_root, "selected.yrkbackup");
    private delegate void CheckDirectory(ReadOnlySpan<byte> bytes);
    // Inspect intentionally normalizes errors and ZipArchive repeats several checks. Exercise
    // this pre-allocation guard directly so a later rejection cannot hide a missing guard.
    private static readonly CheckDirectory CheckZip = typeof(BackupReader)
        .GetMethod("CheckZipDirectory", BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate<CheckDirectory>();

    private static void Put(string root, string name, byte[] bytes)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private void Write() => new BackupWriter().Write(Archive, Source, Password, "test");
    private BackupImportResult Import() => new BackupReader().Import(Archive, Target, Temp, Password, true);
    private void Clean() => Assert.Empty(Directory.EnumerateFileSystemEntries(Temp));
    public void Dispose() => Directory.Delete(_root, true);

    private static byte[] DirectoryZip(int recordLength = 47, ushort count = 1)
    {
        // One local-header byte precedes the central directory; its offset is strictly smaller.
        var zip = new byte[1 + recordLength + 22];
        var record = zip.AsSpan(1, recordLength);
        if (recordLength >= 4) BinaryPrimitives.WriteUInt32LittleEndian(record, 0x02014b50);
        if (recordLength >= 46)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(record[28..], (ushort)(recordLength - 46));
        }
        var end = zip.AsSpan(zip.Length - 22);
        BinaryPrimitives.WriteUInt32LittleEndian(end, 0x06054b50);
        BinaryPrimitives.WriteUInt16LittleEndian(end[8..], count);
        BinaryPrimitives.WriteUInt16LittleEndian(end[10..], count);
        BinaryPrimitives.WriteUInt32LittleEndian(end[12..], (uint)recordLength);
        BinaryPrimitives.WriteUInt32LittleEndian(end[16..], 1);
        return zip;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(46)]
    [InlineData(47)]
    public void Zip_directory_accepts_exact_minimum_and_fixed_record_boundaries(int length)
    {
        var zip = length == 0 ? new byte[22] : DirectoryZip(length);
        if (length == 0) BinaryPrimitives.WriteUInt32LittleEndian(zip, 0x06054b50);
        CheckZip(zip);
    }

    [Theory]
    [InlineData("signature")]
    [InlineData("disk")]
    [InlineData("directory-disk")]
    [InlineData("comment")]
    [InlineData("disk-count")]
    [InlineData("count-limit")]
    [InlineData("offset")]
    [InlineData("extra-record")]
    [InlineData("short-record")]
    [InlineData("record-signature")]
    [InlineData("record-disk")]
    [InlineData("compressed")]
    [InlineData("uncompressed")]
    [InlineData("local-offset")]
    [InlineData("record-length")]
    [InlineData("missing-record")]
    public void Each_zip_directory_rejection_is_independent(string fault)
    {
        var zip = DirectoryZip(fault == "short-record" ? 45 : 47);
        var end = zip.Length - 22;
        void U16(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(offset), value);
        void U32(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(offset), value);
        switch (fault)
        {
            case "signature": zip[end] = 0; break;
            case "disk": U16(end + 4, 1); break;
            case "directory-disk": U16(end + 6, 1); break;
            case "comment": U16(end + 20, 1); break;
            case "disk-count": U16(end + 8, 0); break;
            case "count-limit": U16(end + 8, 1026); U16(end + 10, 1026); break;
            case "offset": U32(end + 12, 0); break;
            case "extra-record": U16(end + 8, 0); U16(end + 10, 0); break;
            case "record-signature": zip[1] = 0; break;
            case "record-disk": U16(1 + 34, 1); break;
            case "compressed": U32(1 + 20, uint.MaxValue); break;
            case "uncompressed": U32(1 + 24, uint.MaxValue); break;
            case "local-offset": U32(1 + 42, 1); break;
            case "record-length": U16(1 + 28, 2); break;
            case "missing-record": U16(end + 8, 2); U16(end + 10, 2); break;
        }
        var error = Assert.Throws<InvalidDataException>(() => CheckZip(zip));
        Assert.Equal(Loc.T(BackupFormat.ReadError), error.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Zip_directory_skips_extra_fields_and_comments_by_their_full_lengths(bool extra)
    {
        var zip = DirectoryZip(50);
        BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(1 + 28), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(1 + (extra ? 30 : 32)), 3);
        CheckZip(zip);
    }

    [Fact]
    public void Zip_directory_rejects_short_end_and_a_self_consistent_excessive_entry_count()
    {
        Assert.Throws<InvalidDataException>(() => CheckZip(new byte[21]));
        const int count = BackupFormat.MaxFileCount + 2;
        var zip = new byte[1 + count * 46 + 22];
        for (var i = 0; i < count; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(1 + i * 46), 0x02014b50);
        var end = zip.AsSpan(zip.Length - 22);
        BinaryPrimitives.WriteUInt32LittleEndian(end, 0x06054b50);
        BinaryPrimitives.WriteUInt16LittleEndian(end[8..], count);
        BinaryPrimitives.WriteUInt16LittleEndian(end[10..], count);
        BinaryPrimitives.WriteUInt32LittleEndian(end[12..], count * 46);
        BinaryPrimitives.WriteUInt32LittleEndian(end[16..], 1);
        Assert.Throws<InvalidDataException>(() => CheckZip(zip));
    }

    [Fact]
    public void Manifest_helpers_reject_mixed_hex_and_paths_outside_root()
    {
        Assert.False(BackupFormat.IsSignatureId("g" + new string('a', 31)));
        Assert.Throws<InvalidDataException>(() => BackupFormat.CheckPath("TrustedCertificates/g" + new string('a', 63) + ".cer"));
        Assert.Throws<InvalidDataException>(() => BackupFormat.Under(_root, "../escape"));
        var header = BackupFormat.Header();
        header[0] = 0;
        Assert.Throws<InvalidDataException>(() => BackupFormat.Key(Password, header));
    }

    [Fact]
    public void Pbkdf_upper_iteration_limit_is_inclusive()
    {
        var header = BackupFormat.Header();
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(35), BackupFormat.MaxPbkdf2Iterations);
        var expected = Rfc2898DeriveBytes.Pbkdf2(Password, header.AsSpan(7, 16), BackupFormat.MaxPbkdf2Iterations, HashAlgorithmName.SHA256, 32);
        Assert.Equal(expected, BackupFormat.Key(Password, header));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"appVersion\":null,\"createdUtc\":\"2026-11-25T00:00:00Z\",\"files\":[]}")]
    public void Manifest_json_requires_constructor_arguments_and_nonnull_values(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<BackupManifest>(json, BackupFormat.Json));

    [Theory]
    [InlineData(128, true)]
    [InlineData(129, false)]
    [InlineData(0, false)]
    public void Writer_version_length_is_inclusive(int length, bool valid)
    {
        Directory.CreateDirectory(Source);
        if (valid)
            Assert.Equal(new string('v', length), new BackupWriter().Write(Archive, Source, Password, new string('v', length)).AppVersion);
        else
        {
            var error = Assert.Throws<IOException>(() => new BackupWriter().Write(Archive, Source, Password, new string('v', length)));
            Assert.Equal(Loc.T(BackupFormat.WriteError), error.Message);
            Assert.Null(error.InnerException);
            Assert.False(File.Exists(Archive));
        }
    }

    [Fact]
    public void Writer_sources_and_manifest_use_ordinal_order_and_all_category_names()
    {
        foreach (var name in new[] { "DigitalIDs/z.pfx", "DigitalIDs/a.p12", "DigitalIDs/B.pfx", "settings.json", "etax.json", "reader-bookmarks.json" })
            Put(Source, name, "{}"u8.ToArray());
        Put(Source, "stamps.json", "{\"MyStamps\":[],\"Last\":null}"u8.ToArray());
        var expected = new[] { "settings.json", "stamps.json", "etax.json", "reader-bookmarks.json", "DigitalIDs/B.pfx", "DigitalIDs/a.p12", "DigitalIDs/z.pfx" };
        Assert.Equal(expected, BackupWriter.Sources(Source));
        Assert.Equal(expected, new BackupWriter().Write(Archive, Source, Password, "test").Files.Select(f => f.Path));
        Assert.Equal(BackupSelection.Signatures, BackupWriter.Category("Signatures/id"));
        Assert.Equal(BackupSelection.TrustedCertificates, BackupWriter.Category("TrustedCertificates/id"));
    }

    [Theory]
    [InlineData(BackupFormat.MaxFileBytes)]
    [InlineData(BackupFormat.MaxFileBytes + 1)]
    public void Writer_and_reader_file_limit_is_inclusive(int length)
    {
        Put(Source, "DigitalIDs/id.pfx", new byte[length]);
        if (length > BackupFormat.MaxFileBytes)
        {
            Assert.Throws<IOException>(Write);
            Assert.False(File.Exists(Archive));
            return;
        }
        Write();
        Assert.Equal(length, Assert.Single(BackupReader.Inspect(Archive, Password).Files).Size);
        Import();
        Assert.Equal(length, new FileInfo(Path.Combine(Target, "DigitalIDs/id.pfx")).Length);
        Clean();
    }

    [Fact]
    public void Writer_and_reader_accept_exact_file_count()
    {
        for (var i = 0; i < BackupFormat.MaxFileCount; i++) Put(Source, $"DigitalIDs/{i:D4}.pfx", []);
        Write();
        Assert.Equal(BackupFormat.MaxFileCount, BackupReader.Inspect(Archive, Password).Files.Count);
        Put(Source, "DigitalIDs/extra.pfx", []);
        Assert.Throws<IOException>(() => new BackupWriter().Write(Path.Combine(_root, "too-many"), Source, Password, "test"));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void Writer_total_limit_includes_manifest_and_accumulates_every_file(int count)
    {
        var bytes = new byte[BackupFormat.MaxFileBytes];
        for (var i = 0; i < count; i++) Put(Source, $"DigitalIDs/{i}.pfx", bytes);
        Assert.Throws<IOException>(Write);
        Assert.False(File.Exists(Archive));
    }

    [Fact]
    public void Writer_preserves_legacy_stamp_bytes_but_removes_stale_embedded_shape_data()
    {
        var legacy = "{ \"MyStamps\" : [], \"Last\" : null }"u8.ToArray();
        Put(Source, "stamps.json", legacy);
        var manifest = new BackupWriter().Write(Archive, Source, Password, "test");
        Assert.Equal(Convert.ToHexString(SHA256.HashData(legacy)), Assert.Single(manifest.Files).Sha256);
        File.Delete(Archive);
        var stale = "{\"MyStamps\":[],\"Last\":null,\"YrkShapes\":{\"Stamps\":[],\"Last\":null}}"u8.ToArray();
        Put(Source, "stamps.json", stale);
        manifest = new BackupWriter().Write(Archive, Source, Password, "test");
        var canonical = "{\"MyStamps\":[],\"Last\":null}"u8.ToArray();
        Assert.Equal(Convert.ToHexString(SHA256.HashData(canonical)), Assert.Single(manifest.Files).Sha256);
    }

    [Fact]
    public void Reader_accepts_a_manifest_padded_to_exact_byte_limit()
    {
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new BackupManifest("test", DateTimeOffset.UtcNow, []), BackupFormat.Json);
        var padded = new byte[BackupFormat.MaxManifestBytes];
        padded.AsSpan().Fill((byte)' ');
        manifest.CopyTo(padded, 0);
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
        using (var entry = zip.CreateEntry("manifest.json").Open()) entry.Write(padded);
        var header = BackupFormat.Header();
        var key = BackupFormat.Key(Password, header);
        var plain = memory.ToArray();
        var encrypted = new byte[39 + plain.Length + 16];
        header.CopyTo(encrypted, 0);
        using (var aes = new AesGcm(key, 16))
            aes.Encrypt(header.AsSpan(23, 12), plain, encrypted.AsSpan(39, plain.Length), encrypted.AsSpan(39 + plain.Length), header);
        CryptographicOperations.ZeroMemory(key);
        File.WriteAllBytes(Archive, encrypted);
        Assert.Empty(BackupReader.Inspect(Archive, Password).Files);
        Assert.Empty(Import().ImportedPaths);
        Clean();
    }

    [Fact]
    public void Bounded_copy_accepts_exact_file_and_total_limits_and_rejects_the_next_byte()
    {
        foreach (var totalBoundary in new[] { false, true })
        {
            using var source = new MemoryStream(new byte[17]);
            using var target = new MemoryStream();
            long total = totalBoundary ? BackupFormat.MaxTotalUncompressedBytes - 17 : 0;
            Assert.Equal(17, BackupFormat.CopyBounded(source, target, 17, ref total));
            Assert.Equal(new byte[17], target.ToArray());
            using var extra = new MemoryStream(new byte[1]);
            if (totalBoundary) Assert.Throws<InvalidDataException>(() => BackupFormat.CopyBounded(extra, target, 17, ref total));
            else
            {
                using var tooBig = new MemoryStream(new byte[18]);
                Assert.Throws<InvalidDataException>(() => BackupFormat.CopyBounded(tooBig, target, 17, ref total));
            }
        }
    }

    [Fact]
    public void Read_bounded_and_atomic_write_preserve_exact_bytes_and_remove_failed_temporary_file()
    {
        var path = Path.Combine(_root, "bounded");
        BackupFormat.AtomicWrite(path, [1, 2, 3]);
        Assert.Equal(new byte[] { 1, 2, 3 }, BackupFormat.ReadBounded(path, 3));
        Assert.Throws<InvalidDataException>(() => BackupFormat.ReadBounded(path, 2));
        Assert.Throws<IOException>(() => BackupFormat.AtomicWrite(path, [9]));
        Assert.Empty(Directory.GetFiles(_root, ".yrk-backup-*.tmp"));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
    }

    [Fact]
    public void Private_staging_protects_parent_and_child_files_with_current_user_access()
    {
        var path = Path.Combine(_root, "new-parent", "staging");
        var create = typeof(BackupReader).GetMethod("CreatePrivateStaging", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Action<string>>();
        create(path);
        var security = new DirectoryInfo(path).GetAccessControl();
        Assert.True(security.AreAccessRulesProtected);
        using var identity = WindowsIdentity.GetCurrent();
        var rules = security.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>();
        var rule = Assert.Single(rules, r => r.IdentityReference.Equals(identity.User));
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
        Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
        Assert.Equal(InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, rule.InheritanceFlags);
        Assert.Equal(PropagationFlags.None, rule.PropagationFlags);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Staging_is_removed_after_success_or_prepare_failure(bool fail)
    {
        const string name = "Signatures/0123456789abcdef0123456789abcdef.yrksig";
        var portable = BackupTests.SignaturePng();
        Put(Source, name, portable);
        new BackupWriter(new Protection()).Write(Archive, Source, Password, "test");
        var reader = new BackupReader(new Protection { Fail = fail });
        if (fail) Assert.Throws<InvalidDataException>(() => reader.Import(Archive, Target, Temp, Password));
        else
        {
            reader.Import(Archive, Target, Temp, Password);
            Assert.Equal(portable, File.ReadAllBytes(Path.Combine(Target, name)));
        }
        Clean();
    }

    private sealed class Protection : IBackupSignatureProtection
    {
        public bool Fail { get; init; }
        public int? ProtectedLength { get; init; }
        public Action? BeforeProtect { get; init; }
        public byte[] Unprotect(byte[] stored) => stored.ToArray();
        public byte[] Protect(byte[] portable)
        {
            BeforeProtect?.Invoke();
            return Fail ? throw new CryptographicException() : ProtectedLength is { } length ? new byte[length] : portable.ToArray();
        }
    }

    [Theory]
    [InlineData(BackupFormat.MaxFileBytes)]
    [InlineData(BackupFormat.MaxFileBytes + 1)]
    public void Reprotected_signature_limit_is_inclusive(int length)
    {
        const string name = "Signatures/0123456789abcdef0123456789abcdef.yrksig";
        Put(Source, name, BackupTests.SignaturePng());
        new BackupWriter(new Protection()).Write(Archive, Source, Password, "test");
        var reader = new BackupReader(new Protection { ProtectedLength = length });
        if (length > BackupFormat.MaxFileBytes) Assert.Throws<InvalidDataException>(() => reader.Import(Archive, Target, Temp, Password));
        else
        {
            reader.Import(Archive, Target, Temp, Password);
            Assert.Equal(length, new FileInfo(Path.Combine(Target, name)).Length);
        }
        Clean();
    }

    [Fact]
    public void Commit_failure_has_localized_error_and_removes_staging()
    {
        const string name = "Signatures/0123456789abcdef0123456789abcdef.yrksig";
        Put(Source, name, BackupTests.SignaturePng());
        new BackupWriter(new Protection()).Write(Archive, Source, Password, "test");
        var reader = new BackupReader(new Protection
        {
            BeforeProtect = () => Directory.CreateDirectory(Path.Combine(Target, name))
        });
        var error = Assert.Throws<IOException>(() => reader.Import(Archive, Target, Temp, Password));
        Assert.Equal(Loc.T(BackupFormat.ImportError), error.Message);
        Assert.Null(error.InnerException);
        Clean();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Stamp_shapes_round_trip_and_stale_sidecars_are_cleared(bool newShapes, bool existing)
    {
        var settings = StampSettings.Deserialize("{\"MyStamps\":[{\"Text\":\"One\",\"Ink\":\"Red\",\"Shape\":\"Box\",\"Date\":\"None\"},{\"Text\":\"Two\",\"Ink\":\"Red\",\"Shape\":\"Box\",\"Date\":\"None\"}],\"Last\":null}"u8.ToArray());
        if (newShapes)
        {
            settings.MyStamps[0] = settings.MyStamps[0] with { Shape = StampShape.Ribbon };
            settings.MyStamps[1] = settings.MyStamps[1] with { Shape = StampShape.Seal };
            settings.Last = settings.MyStamps[1];
        }
        Put(Source, "stamps.json", settings.SerializeLegacy());
        if (newShapes) Put(Source, StampSettings.ShapesFileName, settings.SerializeShapes());
        Write();
        if (existing)
        {
            Put(Target, "stamps.json", "{\"MyStamps\":[],\"Last\":null}"u8.ToArray());
            Put(Target, StampSettings.ShapesFileName, "{\"Stamps\":[],\"Last\":null}"u8.ToArray());
        }
        Import();
        var stampPath = Path.Combine(Target, "stamps.json");
        var restored = StampSettings.Load(stampPath);
        Assert.Equal(settings.MyStamps, restored.MyStamps);
        Assert.Equal(settings.Last, restored.Last);
        using var json = JsonDocument.Parse(File.ReadAllBytes(stampPath));
        Assert.False(json.RootElement.TryGetProperty("YrkShapes", out _));
        var sidecar = StampSettings.ShapesPath(stampPath);
        Assert.Equal(newShapes || existing, File.Exists(sidecar));
        if (File.Exists(sidecar)) Assert.Equal(settings.SerializeShapes(), File.ReadAllBytes(sidecar));
        Clean();
    }

    [Fact]
    public void Coordinator_resets_safety_flag_and_forwards_arguments_on_each_import()
    {
        Put(Source, "settings.json", "{}"u8.ToArray());
        Write();
        Put(Target, "settings.json", "{}"u8.ToArray());
        var calls = 0;
        var coordinator = new BackupImportCoordinator(import: (path, data, temp, password, replace) =>
        {
            Assert.Equal(Archive, path); Assert.Equal(Target, data); Assert.Equal(Temp, temp);
            Assert.True(password.SequenceEqual(Password)); Assert.False(replace);
            calls++;
            return new(new("test", DateTimeOffset.UtcNow, []), new Dictionary<string, string>());
        });
        coordinator.Import(Archive, Target, Temp, Password, false, "test");
        Assert.True(coordinator.SafetyBackupCreated);
        var backups = Directory.GetFiles(Path.Combine(Target, "Backups"));
        Assert.StartsWith("before-import-", Path.GetFileName(Assert.Single(backups)));
        Assert.EndsWith(".yrkbackup", backups[0]);
        File.Delete(Path.Combine(Target, "settings.json"));
        coordinator.Import(Archive, Target, Temp, Password, false, "test");
        Assert.False(coordinator.SafetyBackupCreated);
        Assert.Equal(2, calls);
        Assert.Equal(backups, Directory.GetFiles(Path.Combine(Target, "Backups")));
    }

    [Fact]
    public void Coordinator_uses_supplied_reader_and_writer_for_portable_signature_protection()
    {
        const string id = "0123456789abcdef0123456789abcdef";
        var png = BackupTests.SignaturePng();
        Put(Source, $"Signatures/{id}.yrksig", png);
        Put(Target, $"Signatures/{id}.yrksig", png);
        new BackupWriter(new Protection()).Write(Archive, Source, Password, "test");
        var coordinator = new BackupImportCoordinator(new BackupReader(new Protection()), new BackupWriter(new Protection()));
        coordinator.Import(Archive, Target, Temp, Password, false, "test");
        Assert.True(coordinator.SafetyBackupCreated);
        Assert.Equal(png, File.ReadAllBytes(Path.Combine(Target, $"Signatures/{id} (นำเข้า).yrksig")));
        Clean();
    }
}
