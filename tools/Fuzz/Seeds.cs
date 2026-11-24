using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.Services.Backup;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Security;
using Yrk.PdfStudio.Core.Pdf.Signatures;
using Yrk.PdfStudio.Core.Pdf.Text;

namespace Yrk.Fuzz;

internal static class Seeds
{
    internal static void Generate()
    {
        using var temp = new TempArea(Path.Combine(Program.Work, "seed-tmp"));
        var root = Path.Combine(Program.FuzzDirectory, "seeds");
        void Put(string target, string name, byte[] data)
        {
            if (data.Length >= 40_000) throw new InvalidOperationException("Seed too large: " + name);
            var dir = Path.Combine(root, target);
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name), data);
        }
        void Pdf(string name, byte[] data) { Put("cos", name + ".pdf", data); Put("sig", name + ".pdf", data); }
        var report = MakePdf();
        Pdf("report", report);
        Pdf("form", MakePdf(form: true));
        Pdf("rotated", MakePdf(rotate: 90));
        Pdf("encrypted", PdfSecurity.Protect(report, new PdfProtection("corpus-open", "corpus-owner", PdfPermissions.All)));
        // Synthetic identity only; no key is persisted. No timestamp/revocation service is supplied.
        using (var key = RSA.Create(2048))
        {
            var request = new CertificateRequest("CN=Fuzz Synthetic Signer", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
            Pdf("signed", PdfSigner.SignAsync(report, new PdfSignRequest(certificate)).GetAwaiter().GetResult());
        }
        var font = new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts") + Path.DirectorySeparatorChar).AbsoluteUri + "#Sarabun";
        var blocks = TextShaper.ToBlocks([(0, new NormalizedPoint(.1, .2), new PdfColor(0, 0, 0),
            TextShaper.Shape("ภาษาไทย น้ำใจ ทดสอบ 123", font, false, false, 16))]);
        Pdf("thai", PdfTextWriter.AddText(report, blocks));

        var path = Path.Combine(temp.Path, "settings.json");
        new AppSettings { Language = "th", Theme = "dark" }.Save(path);
        Put("settings", "settings.json", File.ReadAllBytes(path));
        path = Path.Combine(temp.Path, "stamps.json");
        new StampSettings().Save(path);
        Put("stamps", "stamps.json", File.ReadAllBytes(path));
        path = Path.Combine(temp.Path, "etax.json");
        new ETaxSettings { LastNumber = "INV-0001", VatRate = 7 }.Save(path);
        Put("etax", "etax.json", File.ReadAllBytes(path));
        path = Path.Combine(temp.Path, "recent.json");
        using (RecentFiles.UseStorage(path)) RecentFiles.Add(Targets.DocumentKey);
        Put("recent", "recent.json", File.ReadAllBytes(path));
        Put("recent", "times.json", File.ReadAllBytes(Path.Combine(temp.Path, "recent-times.json")));
        ReaderBookmarks.FilePath = Path.Combine(temp.Path, "reader-bookmarks.json");
        ReaderBookmarks.Add(Targets.DocumentKey, 0, "ตัวอย่าง", "blue");
        Put("bookmarks", "bookmarks.json", File.ReadAllBytes(ReaderBookmarks.FilePath));
        ReadingPositions.FilePath = Path.Combine(temp.Path, "reading-positions.json");
        ReadingPositions.Save(Targets.DocumentKey, 1);
        Put("positions", "positions.json", File.ReadAllBytes(ReadingPositions.FilePath));
        RecoveryStore.Folder = temp.Path;
        var recoveryPdf = Path.Combine(temp.Path, "copy.pdf");
        File.WriteAllBytes(recoveryPdf, report);
        RecoveryStore.Keep(Targets.RecoveryId, recoveryPdf, Targets.DocumentKey, "Synthetic document");
        Put("recovery", "recovery.json", File.ReadAllBytes(Path.Combine(temp.Path, Targets.RecoveryId + ".json")));

        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"><path d=\"M0 0L40 0L20 20Z\"/></svg>";
        path = Path.Combine(temp.Path, "art.svg");
        File.WriteAllText(path, svg);
        Put("signature-art", "vector.yrksig", SignatureArt.FromVector(SvgImport.Load(path)).Serialize());
        var clipboard = new Targets.MemoryClipboard();
        using (var pages = new PageClipboard(clipboard, Path.Combine(temp.Path, "clipboard")))
        {
            var allocated = pages.Allocate();
            File.WriteAllBytes(allocated, report);
            pages.Publish(allocated, 1, cut: false);
            Put("page-clipboard", "pages.json", Encoding.UTF8.GetBytes(clipboard.Text.Replace(
                JsonSerializer.Serialize(allocated), "\"$HARNESS_PDF\"", StringComparison.Ordinal)));
        }
        var svgSamples = new[] { svg,
            "<svg><g transform=\"translate(3,4) rotate(15) scale(2)\"><rect width=\"20\" height=\"10\" fill=\"rgb(1,100,200)\"/></g></svg>",
            "<svg><circle cx=\"20\" cy=\"20\" r=\"15\" fill=\"rgb(50%,0%,100%)\" opacity=\"50%\"/></svg>",
            "<svg><path d=\"M0 0 C10 30 20 -10 40 20\" style=\"fill:none;stroke:#123;stroke-width:2;opacity:.7\"/></svg>",
        };
        for (var i = 0; i < svgSamples.Length; i++) Put("svg", $"sample-{i}.svg", Encoding.UTF8.GetBytes(svgSamples[i]));

        // Real writer, real schemas and valid encrypted archives, with fresh isolated source directories.
        var source = Path.Combine(temp.Path, "backup-source");
        Directory.CreateDirectory(source);
        new AppSettings { Language = "th" }.Save(Path.Combine(source, "settings.json"));
        new StampSettings().Save(Path.Combine(source, "stamps.json"));
        for (var i = 0; i < 2; i++)
        {
            if (i == 1) new ETaxSettings { VatRate = 7 }.Save(Path.Combine(source, "etax.json"));
            var archive = Path.Combine(temp.Path, $"valid-{i}.yrkbackup");
            new BackupWriter(new Targets.PortableProtection()).Write(archive, source, Targets.Password, "fuzz");
            var bytes = File.ReadAllBytes(archive);
            Put("backup-inspect", $"valid-{i}.yrkbackup", bytes);
            Put("backup-import", $"valid-{i}.yrkbackup", bytes);
            Put("backup-zip", $"valid-{i}.zip", DecryptZip(bytes));
        }
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
        var total = files.Sum(f => new FileInfo(f).Length);
        if (total >= 300_000) throw new InvalidOperationException("Total seed size exceeds limit.");
        Console.WriteLine($"Generated {files.Length} synthetic seeds, {total} bytes.");
    }

    private static byte[] DecryptZip(byte[] bytes)
    {
        var header = bytes.AsSpan(0, BackupFormat.HeaderBytes);
        var key = BackupFormat.Key(Targets.Password, header);
        try
        {
            var plain = new byte[bytes.Length - header.Length - BackupFormat.TagBytes];
            using var aes = new AesGcm(key, BackupFormat.TagBytes);
            aes.Decrypt(header.Slice(7 + BackupFormat.SaltBytes, BackupFormat.NonceBytes),
                bytes.AsSpan(header.Length, plain.Length), bytes.AsSpan(bytes.Length - BackupFormat.TagBytes), plain, header);
            // Sanity check that this is the writer's plaintext ZIP, not an arbitrary seed blob.
            using var stream = new MemoryStream(plain);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            _ = zip.GetEntry("manifest.json") ?? throw new InvalidDataException("Missing generated manifest.");
            return plain;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    // Reduced CorpusPdfFactory-style: synthetic objects and computed classic xref, no test reference/PDFium.
    private static byte[] MakePdf(bool form = false, int rotate = 0)
    {
        const string content = "BT /F1 16 Tf 40 740 Td (Synthetic report 123) Tj ET";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R" + (form ? " /AcroForm << /Fields [6 0 R] /DA (/F1 12 Tf 0 g) /DR << /Font << /F1 5 0 R >> >> >>" : "") + " >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            FormattableString.Invariant($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Rotate {rotate} /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R {(form ? "/Annots [6 0 R]" : "")} >>"),
            FormattableString.Invariant($"<< /Length {content.Length} >>\nstream\n{content}\nendstream"),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        if (form) objects.Add("<< /Type /Annot /Subtype /Widget /FT /Tx /T (Name) /V (Test) /Rect [40 650 200 680] /P 3 0 R /F 4 >>");
        using var output = new MemoryStream();
        void Append(string text) => output.Write(Encoding.Latin1.GetBytes(text));
        Append("%PDF-1.7\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            Append(FormattableString.Invariant($"{i + 1} 0 obj\n{objects[i]}\nendobj\n"));
        }
        var xref = output.Position;
        Append(FormattableString.Invariant($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n"));
        foreach (var offset in offsets) Append(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        Append(FormattableString.Invariant($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
        return output.ToArray();
    }
}
