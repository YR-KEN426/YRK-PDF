using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services.Backup;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class BackupReaderChecksTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(PrivateTempDirectory.Path, "backup-reader-checks-" + Guid.NewGuid().ToString("N"))).FullName;
    private static ReadOnlySpan<char> Password => ['t', 'e', 's', 't', '-', 'ก', 'ข', 'ค'];
    private const string SignatureId = "0123456789abcdef0123456789abcdef";
    private static readonly byte[] Payload = "{}"u8.ToArray();
    private string Archive => Path.Combine(_root, "backup.yrkbackup");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData(220, true)]
    [InlineData(221, false)]
    public void Path_length_limit_includes_folder_separator_and_extension(int length, bool valid)
    {
        var path = "DigitalIDs/" + new string('a', length - "DigitalIDs/.pfx".Length) + ".pfx";
        Assert.Equal(length, path.Length);
        CheckPath(path, valid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("DigitalIDs\\id.pfx")]
    [InlineData("DigitalIDs/id:pfx")]
    [InlineData("/DigitalIDs/id.pfx")]
    [InlineData("DigitalIDs//id.pfx")]
    [InlineData("DigitalIDs/")]
    [InlineData("DigitalIDs/./id.pfx")]
    [InlineData("DigitalIDs/../id.pfx")]
    [InlineData("./id.pfx")]
    [InlineData("../id.pfx")]
    [InlineData("DigitalIDs/.")]
    [InlineData("DigitalIDs/..")]
    [InlineData("DigitalIDs/id.pfx.")]
    [InlineData("DigitalIDs/id.pfx ")]
    [InlineData("DigitalIDs./id.pfx")]
    [InlineData("DigitalIDs /id.pfx")]
    [InlineData("id.pfx")]
    [InlineData("DigitalIDs/sub/id.pfx")]
    public void Unsafe_or_noncanonical_path_parts_are_rejected(string path) => CheckPath(path, false);

    [Theory]
    [InlineData(0, false)]
    [InlineData(31, false)]
    [InlineData(32, true)]
    [InlineData(60, false)]
    [InlineData(62, false)]
    [InlineData(34, false)]
    [InlineData(124, false)]
    [InlineData(63, false)]
    [InlineData(42, false)]
    [InlineData(127, false)]
    public void Path_character_checks_include_control_boundaries_and_DEL(int character, bool valid) =>
        CheckPath("DigitalIDs/a" + (char)character + "b.pfx", valid);

    public static IEnumerable<object[]> DeviceNames()
    {
        foreach (var name in new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }
            .Concat("123456789¹²³".SelectMany(c => new[] { "COM" + c, "LPT" + c })))
        {
            yield return ["DigitalIDs/" + name + ".pfx"];
            yield return ["DigitalIDs/" + name.ToLowerInvariant() + ".txt.p12"];
            yield return ["DigitalIDs/" + name + " .pfx"];
        }
    }

    [Theory]
    [MemberData(nameof(DeviceNames))]
    public void Device_names_are_rejected_case_insensitively_even_before_extensions(string path) => CheckPath(path, false);

    [Theory]
    [InlineData("DigitalIDs/COM0.pfx", true)]
    [InlineData("DigitalIDs/COM10.pfx", true)]
    [InlineData("DigitalIDs/LPT0.p12", true)]
    [InlineData("DigitalIDs/LPT10.p12", true)]
    [InlineData("DigitalIDs/con.txt.pfx", false)]
    [InlineData("DigitalIDs/console.pfx", true)]
    [InlineData("DigitalIDs/id.pfx", true)]
    [InlineData("DigitalIDs/id.PFX", true)]
    [InlineData("DigitalIDs/id.p12", true)]
    [InlineData("DigitalIDs/id.P12", true)]
    [InlineData("DigitalIDs/id.cer", false)]
    [InlineData("DigitalIDs/id.yrksig", false)]
    [InlineData("DigitalIDs/id", false)]
    [InlineData("digitalids/id.pfx", false)]
    [InlineData("Other/id.pfx", false)]
    [InlineData("Signatures/" + SignatureId + ".yrksig", true)]
    [InlineData("Signatures/" + SignatureId + ".YRKSIG", false)]
    [InlineData("Signatures/" + SignatureId + ".pfx", false)]
    [InlineData("Signatures/not-an-id.yrksig", false)]
    [InlineData("signatures/" + SignatureId + ".yrksig", false)]
    public void Folder_and_extension_allowlist_is_exact(string path, bool valid) => CheckPath(path, valid);

    [Theory]
    [InlineData(64, 'a', ".cer", true)]
    [InlineData(64, 'F', ".cer", true)]
    [InlineData(63, 'a', ".cer", false)]
    [InlineData(65, 'a', ".cer", false)]
    [InlineData(64, 'g', ".cer", false)]
    [InlineData(64, 'a', ".CER", false)]
    [InlineData(64, 'a', ".pfx", false)]
    public void Trusted_certificate_names_require_a_64_character_hex_fingerprint(int length, char character, string extension, bool valid) =>
        CheckPath("TrustedCertificates/" + new string(character, length) + extension, valid);

    [Theory]
    [InlineData(31, false)]
    [InlineData(32, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Signature_ID_length_limits_allow_valid_import_suffixes(int length, bool valid)
    {
        // Leading zeroes keep n == 2 while exercising the full permitted ID length.
        var id = length <= 32 ? SignatureId[..length]
            : SignatureId + " (นำเข้า) (" + new string('0', length - 32 - " (นำเข้า) (2)".Length) + "2)";
        Assert.Equal(length, id.Length);
        Assert.Equal(valid, BackupFormat.IsSignatureId(id));
        CheckPath("Signatures/" + id + ".yrksig", valid);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData(" (นำเข้า)", true)]
    [InlineData(" (นำเข้า) (2)", true)]
    [InlineData(" (นำเข้า) (2147483647)", true)]
    [InlineData(" (นำเข้า) (1)", false)]
    [InlineData(" (นำเข้า) (0)", false)]
    [InlineData(" (นำเข้า) (-2)", false)]
    [InlineData(" (นำเข้า) (2147483648)", false)]
    [InlineData(" (นำเข้า) (x)", false)]
    [InlineData(" (นำเข้า) ()", false)]
    [InlineData(" (นำเข้า) (2", false)]
    [InlineData("(นำเข้า)", false)]
    [InlineData(" (imported)", false)]
    [InlineData("x", false)]
    public void Signature_ID_suffix_grammar_is_checked(string suffix, bool valid) =>
        Assert.Equal(valid, BackupFormat.IsSignatureId(SignatureId + suffix));

    [Theory]
    [InlineData('F', true)]
    [InlineData('g', false)]
    [InlineData('๑', false)]
    public void Signature_ID_prefix_requires_ASCII_hex(char character, bool valid) =>
        Assert.Equal(valid, BackupFormat.IsSignatureId(new string(character, 32)));

    [Theory]
    [InlineData("settings.json", true)]
    [InlineData("stamps.json", true)]
    [InlineData("etax.json", true)]
    [InlineData("reader-bookmarks.json", true)]
    [InlineData("Settings.json", false)]
    [InlineData("settings.json.bak", false)]
    [InlineData("DigitalIDs/settings.json", false)]
    [InlineData("manifest.json", false)]
    [InlineData("", false)]
    public void Settings_names_are_an_exact_root_allowlist(string path, bool valid)
    {
        Assert.Equal(valid, BackupFormat.IsSettings(path));
        CheckPath(path, valid);
    }

    [Theory]
    [InlineData("manifest.json", false, false)]
    [InlineData("manifest.json", true, true)]
    [InlineData("Manifest.json", true, false)]
    [InlineData("DigitalIDs/manifest.json", true, false)]
    [InlineData("manifest.json/", true, false)]
    [InlineData("settings.json", true, true)]
    public void Manifest_path_is_allowed_only_in_manifest_mode(string path, bool manifest, bool valid) =>
        CheckPath(path, valid, manifest);

    [Theory]
    [InlineData("valid")]
    [InlineData("version-128")]
    [InlineData("lowercase-hash")]
    [InlineData("empty-version")]
    [InlineData("whitespace-version")]
    [InlineData("long-version")]
    [InlineData("default-date")]
    [InlineData("missing-file")]
    [InlineData("extra-file")]
    [InlineData("short-hash")]
    [InlineData("non-hex-hash")]
    [InlineData("wrong-hash")]
    [InlineData("negative-size")]
    [InlineData("wrong-size")]
    [InlineData("wrong-path")]
    [InlineData("manifest-as-data")]
    public void Inspect_checks_authenticated_manifest_fields(string fault)
    {
        var original = WriteBackup();
        var file = Assert.Single(original.Files);
        var manifest = fault switch
        {
            "version-128" => original with { AppVersion = new string('v', 128) },
            "empty-version" => original with { AppVersion = "" },
            "whitespace-version" => original with { AppVersion = " \t" },
            "long-version" => original with { AppVersion = new string('v', 129) },
            "default-date" => original with { CreatedUtc = default },
            "missing-file" => original with { Files = [] },
            "extra-file" => original with { Files = [file, file] },
            _ => original with { Files = [fault switch
            {
                "lowercase-hash" => file with { Sha256 = file.Sha256.ToLowerInvariant() },
                "short-hash" => file with { Sha256 = file.Sha256[..63] },
                "non-hex-hash" => file with { Sha256 = new string('g', 64) },
                "wrong-hash" => file with { Sha256 = new string('0', 64) },
                "negative-size" => file with { Size = -1 },
                "wrong-size" => file with { Size = file.Size + 1 },
                "wrong-path" => file with { Path = "etax.json" },
                "manifest-as-data" => file with { Path = "manifest.json" },
                _ => file
            }] }
        };
        Encrypt(MakeZip(manifest));
        if (fault is "valid" or "version-128" or "lowercase-hash")
        {
            var inspected = BackupReader.Inspect(Archive, Password);
            Assert.Equal(manifest.AppVersion, inspected.AppVersion);
            Assert.Equal(manifest.CreatedUtc, inspected.CreatedUtc);
            Assert.Equal(manifest.Files, inspected.Files);
        }
        else Reject();
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("end-signature")]
    [InlineData("disk")]
    [InlineData("directory-disk")]
    [InlineData("comment")]
    [InlineData("disk-count")]
    [InlineData("count-too-small")]
    [InlineData("count-too-large")]
    [InlineData("directory-length")]
    [InlineData("directory-offset")]
    [InlineData("record-signature")]
    [InlineData("record-disk")]
    [InlineData("zip64-compressed")]
    [InlineData("zip64-uncompressed")]
    [InlineData("local-offset")]
    [InlineData("record-length")]
    [InlineData("truncated")]
    public void Inspect_checks_authenticated_ZIP_directory_metadata(string fault)
    {
        var zip = MakeZip(WriteBackup());
        var end = zip.Length - 22;
        var directory = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(end + 16));
        switch (fault)
        {
            case "end-signature": zip[end] = 0; break;
            case "disk": Write16(zip, end + 4, 1); break;
            case "directory-disk": Write16(zip, end + 6, 1); break;
            case "comment": Write16(zip, end + 20, 1); break;
            case "disk-count": Write16(zip, end + 8, 1); break;
            case "count-too-small": Write16(zip, end + 8, 1); Write16(zip, end + 10, 1); break;
            case "count-too-large": Write16(zip, end + 8, 3); Write16(zip, end + 10, 3); break;
            case "directory-length": Write32(zip, end + 12, 0); break;
            case "directory-offset": Write32(zip, end + 16, uint.MaxValue); break;
            case "record-signature": zip[directory] = 0; break;
            case "record-disk": Write16(zip, directory + 34, 1); break;
            case "zip64-compressed": Write32(zip, directory + 20, uint.MaxValue); break;
            case "zip64-uncompressed": Write32(zip, directory + 24, uint.MaxValue); break;
            case "local-offset": Write32(zip, directory + 42, (uint)directory); break;
            case "record-length": Write16(zip, directory + 28, ushort.MaxValue); break;
            case "truncated": zip = zip[..21]; break;
        }
        Encrypt(zip);
        if (fault == "valid") Assert.Single(BackupReader.Inspect(Archive, Password).Files);
        else Reject();
    }

    private static void CheckPath(string path, bool valid, bool manifest = false)
    {
        if (valid) BackupFormat.CheckPath(path, manifest);
        else
        {
            var error = Assert.Throws<InvalidDataException>(() => BackupFormat.CheckPath(path, manifest));
            Assert.Equal(Loc.T(BackupFormat.ReadError), error.Message);
        }
    }

    private BackupManifest WriteBackup()
    {
        var source = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
        File.WriteAllBytes(Path.Combine(source, "settings.json"), Payload);
        var manifest = new BackupWriter().Write(Archive, source, Password, "1.2.0-test");
        var inspected = BackupReader.Inspect(Archive, Password);
        Assert.Equal(manifest.AppVersion, inspected.AppVersion);
        Assert.Equal(manifest.CreatedUtc, inspected.CreatedUtc);
        Assert.Equal(manifest.Files, inspected.Files);
        return manifest;
    }

    private static byte[] MakeZip(BackupManifest manifest)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var file in new[] { ("settings.json", Payload), ("manifest.json", JsonSerializer.SerializeToUtf8Bytes(manifest, BackupFormat.Json)) })
            {
                using var entry = zip.CreateEntry(file.Item1, CompressionLevel.Optimal).Open();
                entry.Write(file.Item2);
            }
        return memory.ToArray();
    }

    private void Reject()
    {
        var before = Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories).Order().ToArray();
        var error = Assert.Throws<InvalidDataException>(() => BackupReader.Inspect(Archive, Password));
        Assert.Equal(Loc.T(BackupFormat.ReadError), error.Message);
        Assert.Null(error.InnerException);
        Assert.Equal(before, Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories).Order());
    }

    private void Encrypt(byte[] zip)
    {
        // Same independently constructed authenticated format as BackupTests.Encrypt.
        var header = new byte[39];
        "YRKBAK1"u8.CopyTo(header);
        RandomNumberGenerator.Fill(header.AsSpan(7, 28));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(35), BackupFormat.Pbkdf2Iterations);
        var key = Rfc2898DeriveBytes.Pbkdf2(Password, header.AsSpan(7, 16), BackupFormat.Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);
        try
        {
            var bytes = new byte[39 + zip.Length + 16];
            header.CopyTo(bytes, 0);
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(header.AsSpan(23, 12), zip, bytes.AsSpan(39, zip.Length), bytes.AsSpan(39 + zip.Length, 16), header);
            File.WriteAllBytes(Archive, bytes);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static void Write16(byte[] bytes, int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), value);
    private static void Write32(byte[] bytes, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
}
