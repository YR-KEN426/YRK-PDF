using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.Services.Backup;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.Fuzz;

internal static class Targets
{
    internal static readonly string[] Names = ["cos", "sig", "backup-inspect", "backup-import", "backup-zip",
        "settings", "stamps", "etax", "recent", "bookmarks", "positions", "recovery", "signature-art", "page-clipboard", "svg"];
    internal const string Password = "fuzz-backup-only";
    // Lookup key only: no PDF is opened or written at this location.
    internal const string DocumentKey = @"C:\yrk-fuzz-synthetic\document.pdf";
    internal const string RecoveryId = "11111111111111111111111111111111";

    // Explicit expected exceptions from the REAL entry-point contracts:
    // cos: parser/filters/security throw PdfException (including PdfPasswordRequiredException).
    // sig: Verify handles malformed PDF/CMS internally and returns results; none should escape.
    // backup-inspect/import/zip: BackupReader maps rejected input to InvalidDataException.
    //   Import's commit IOException is an I/O failure, NOT silently treated as malformed data.
    // settings/stamps/etax/recent/bookmarks/positions/recovery: bad JSON is handled internally;
    //   no escaping exception expected. digital-sign is skipped (private readonly path).
    // signature-art: Deserialize translates damaged stored artwork to FormatException.
    // page-clipboard: ReadSource handles JsonException/unsafe paths internally; none may escape.
    // svg: Load translates bad XML/missing drawable shapes to FormatException.
    // NEVER whitelist ArgumentException, IndexOutOfRange, InvalidCast, OOM or general Exception.
    private static bool Expected(string target, Exception ex) => target switch
    {
        "cos" => ex is PdfException,
        "backup-inspect" or "backup-import" or "backup-zip" => ex is InvalidDataException,
        "signature-art" or "svg" => ex is FormatException,
        _ => false,
    };

    internal static void Execute(string target, byte[] input, string root)
    {
        try { Invoke(target, input, root); }
        catch (Exception ex) when (Expected(target, ex)) { }
    }

    private static void Invoke(string target, byte[] input, string root)
    {
        var path = Path.Combine(root, target == "svg" ? "input.svg" : "input.json");
        File.WriteAllBytes(path, input);
        switch (target)
        {
            case "cos":
                var document = CosDocument.Load(input, "corpus-open");
                _ = document.Catalog;
                foreach (var id in document.ObjectIds.ToArray()) _ = document.GetObject(id);
                _ = document.GetPages();
                break;
            case "sig":
                // Both signer and TSA chain builders use NoCheck + DisableCertificateDownloads.
                var signatures = PdfSignatureVerifier.Verify(input, new PdfVerifyOptions(CheckRevocation: false)
                { CustomTrustRoots = new X509Certificate2Collection() });
                foreach (var signature in signatures) signature.Certificate?.Dispose();
                break;
            case "backup-inspect": _ = BackupReader.Inspect(path, Password); break;
            case "backup-import": Import(path, root); break;
            case "backup-zip":
                var archive = Path.Combine(root, "wrapped.yrkbackup");
                EncryptZip(input, archive, root);
                _ = BackupReader.Inspect(archive, Password);
                Import(archive, root);
                break;
            case "settings": _ = AppSettings.Load(path); break;
            case "stamps":
                File.WriteAllBytes(StampSettings.ShapesPath(path), input);
                _ = StampSettings.Load(path); break;
            case "etax": _ = ETaxSettings.Load(path); break;
            case "recent":
                File.WriteAllBytes(Path.Combine(root, "input-times.json"), input);
                using (RecentFiles.UseStorage(path)) _ = RecentFiles.Items.Count;
                break;
            case "bookmarks": ReaderBookmarks.FilePath = path; _ = ReaderBookmarks.Get(DocumentKey); break;
            case "positions": ReadingPositions.FilePath = path; _ = ReadingPositions.GetPageIndex(DocumentKey); break;
            case "recovery":
                RecoveryStore.Folder = root;
                File.Move(path, Path.Combine(root, RecoveryId + ".json"));
                File.WriteAllBytes(Path.Combine(root, RecoveryId + ".pdf"), []);
                _ = RecoveryStore.List(); break;
            case "signature-art": _ = SignatureArt.Deserialize(File.ReadAllBytes(path)); break;
            case "page-clipboard":
                // Expand only the synthetic corpus token; arbitrary input paths are validated by ReadSource.
                var page = Path.Combine(root, "yrk-pages-11111111111111111111111111111111.pdf");
                File.WriteAllBytes(page, []);
                var payload = File.ReadAllText(path).Replace("\"$HARNESS_PDF\"", JsonSerializer.Serialize(page), StringComparison.Ordinal);
                using (var clipboard = new PageClipboard(new MemoryClipboard { Text = payload }, root))
                    _ = clipboard.ReadSource();
                break;
            case "svg": _ = SvgImport.Load(path); break; // Main and worker both have [STAThread].
            default: throw new ArgumentException("Unknown target.");
        }
    }

    private static void Import(string path, string root) => new BackupReader(new PortableProtection()).Import(
        path, Path.Combine(root, "data"), Path.Combine(root, "staging"), Password, replaceSettings: true);

    internal sealed class PortableProtection : IBackupSignatureProtection
    {
        public byte[] Protect(byte[] portable) => portable.ToArray();
        public byte[] Unprotect(byte[] stored) => stored.ToArray();
    }

    // BackupWriter has no raw-ZIP overload. Obtain its real envelope, then reauthenticate the
    // mutated plaintext ZIP with the exact Header/Key/AES-GCM primitives used by that writer.
    // Do not repack: central-directory and manifest/path mutations must survive.
    internal static void EncryptZip(byte[] zip, string path, string root)
    {
        var source = Path.Combine(root, "writer-source");
        Directory.CreateDirectory(source);
        new BackupWriter(new PortableProtection()).Write(path, source, Password, "fuzz");
        var header = File.ReadAllBytes(path)[..BackupFormat.HeaderBytes];
        var key = BackupFormat.Key(Password, header);
        try
        {
            var encrypted = new byte[header.Length + zip.Length + BackupFormat.TagBytes];
            header.CopyTo(encrypted, 0);
            using var aes = new AesGcm(key, BackupFormat.TagBytes);
            aes.Encrypt(header.AsSpan(7 + BackupFormat.SaltBytes, BackupFormat.NonceBytes), zip,
                encrypted.AsSpan(header.Length, zip.Length), encrypted.AsSpan(header.Length + zip.Length), header);
            File.WriteAllBytes(path, encrypted);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    internal sealed class MemoryClipboard : IPageClipboard
    {
        internal string Text { get; set; } = "";
        public PageClipboardData Read() => new(Text, []);
        public void WritePages(string payload) => Text = payload;
    }
}
