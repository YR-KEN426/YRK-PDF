using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Buffers.Binary;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Signatures;
using Yrk.PdfStudio.Core.Pdf.Text;

namespace Yrk.PdfStudio.Core.Tests;

internal sealed record CorpusSample(string Name, string Path, int Pages, string Query, string? Password = null);

/// <summary>Synthetic documents only; all generated files live in the caller's test directory.</summary>
internal static class CorpusPdfFactory
{
    public const string ThaiText = "ภาษาไทย สัญญา ผู้ใช้งาน น้ำใจ ทดสอบ 123";
    public static readonly string[] Names = ["scan", "word-like", "signed", "password", "mixed-pages", "thai", "form", "large-500"];
    public const string WordThaiText = "ลมทะเล พานก";

    public static async Task<CorpusSample> CreateAsync(string name, string directory, PdfiumEngine engine)
    {
        var path = System.IO.Path.Combine(directory, name + ".pdf");
        switch (name)
        {
            case "scan":
                // An original 600x840 grayscale raster, covering the entire A4 page, with no text objects.
                var pixels = new byte[600 * 840];
                for (var y = 0; y < 840; y++)
                for (var x = 0; x < 600; x++)
                    pixels[y * 600 + x] = (byte)(y > 80 && y < 760 && y % 40 < 5 && x > 45 && x < 555 ? 45 : 240);
                Write(path,
                [
                    "<< /Type /Catalog /Pages 2 0 R >>",
                    "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                    "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Im0 5 0 R >> >> /Contents 4 0 R >>",
                    Stream("q 595 0 0 842 0 0 cm /Im0 Do Q"),
                    Stream(Encoding.Latin1.GetString(pixels), "/Type /XObject /Subtype /Image /Width 600 /Height 840 /ColorSpace /DeviceGray /BitsPerComponent 8"),
                ]);
                return new(name, path, 1, "absent");
            case "word-like":
                var report = TestPdfFactory.CreateReportPdf(System.IO.Path.Combine(directory, "report-source.pdf"));
                var table = TestPdfFactory.CreateTablePdf(System.IO.Path.Combine(directory, "table-source.pdf"));
                await using (var first = await engine.OpenAsync(report))
                await using (var second = await engine.OpenAsync(table))
                    await engine.CombineAsync([first, second, first], path);
                AddEmbeddedText(path, Enumerable.Range(0, 3).Select(page => (page, $"Corpus report {page + 1}")));
                return new(name, path, 3, "report");
            case "signed":
                TestPdfFactory.CreateReportPdf(path);
                // Same ephemeral identity and signing helpers used by SignatureTests; no stored personal ID.
                using (var signer = X509CertificateLoader.LoadPkcs12(
                    DigitalIdFactory.CreateSelfSigned("Corpus Test Signer", null, null, "corpus-test"),
                    "corpus-test", X509KeyStorageFlags.EphemeralKeySet))
                    File.WriteAllBytes(path, await PdfSigner.SignAsync(File.ReadAllBytes(path), new PdfSignRequest(signer)));
                return new(name, path, 1, "report");
            case "password":
                TestPdfFactory.CreateReportPdf(path);
                File.WriteAllBytes(path, ProtectedPdfFactory.Legacy(File.ReadAllBytes(path), 4, "AESV2", "corpus-open", "corpus-owner"));
                return new(name, path, 1, "report", "corpus-open");
            case "mixed-pages":
                CreatePages(path, 4, mixed: true);
                return new(name, path, 4, "Corpus");
            case "thai":
                CreatePages(path, 1, empty: true);
                AddEmbeddedText(path, [(0, ThaiText)]);
                return new(name, path, 1, "ภาษาไทย");
            case "form":
                TestPdfFactory.CreateFormPdf(path);
                return new(name, path, 1, "Application");
            case "large-500":
                CreatePages(path, 500);
                return new(name, path, 500, "Corpus");
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown corpus sample.");
        }
    }

    private static void AddEmbeddedText(string path, IEnumerable<(int Page, string Text)> lines)
    {
        var blocks = Sta.Run(() => TextShaper.ToBlocks(lines.Select(line =>
            (line.Page, new NormalizedPoint(.12, .12), new PdfColor(0, 0, 0),
                TextShaper.Shape(line.Text, new Uri(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts") + System.IO.Path.DirectorySeparatorChar).AbsoluteUri + "#Sarabun", false, false, 18))).ToArray()));
        // Keep this corpus independent of fonts installed by the user and catch accidental fallback.
        Assert.All(blocks.SelectMany(b => b.Runs), run => Assert.Contains("Sarabun", run.Font.PostScriptName, StringComparison.Ordinal));
        File.WriteAllBytes(path, PdfTextWriter.AddText(File.ReadAllBytes(path), blocks));
    }

    internal static byte[] WordThaiPdf(bool? typedStream)
    {
        var source = new CosNewDocument();
        var root = source.Reserve();
        var pages = source.Reserve();
        var page = source.Add(new CosDictionary().Set("Type", new CosName("Page")).Set("Parent", pages)
            .Set("MediaBox", CosArray.FromNumbers(0, 0, 595, 842)));
        source.Set(pages, new CosDictionary().Set("Type", new CosName("Pages"))
            .Set("Count", new CosInteger(1)).Set("Kids", new CosArray([page])));
        source.Set(root, new CosDictionary().Set("Type", new CosName("Catalog")).Set("Pages", pages));

        string[] fragments = ["ลม", "ทะเ", "ล", " ", "พา", "นก"];
        var shaped = Sta.Run(() =>
        {
            var family = new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts") + Path.DirectorySeparatorChar).AbsoluteUri + "#Sarabun";
            var lines = fragments.Select(fragment => TextShaper.Shape(fragment, family, fragment == " ", false, 24)).ToArray();
            return TextShaper.ToShapedTexts(lines);
        });
        var document = CosDocument.Load(source.Build(root));
        var update = new CosIncrementalUpdate(document);
        var edit = new CosPageEdit(document, document.GetPages()[0]);
        var fontResources = shaped.SelectMany(fragment => fragment.Runs).GroupBy(run => run.Font)
            .Select((runs, index) =>
            {
                var font = PdfTextWriter.AddFont(update, runs.Key, runs.SelectMany(run => run.Glyphs), index);
                return (Font: runs.Key, Name: edit.AddResource("Font", "WordFont", font.Reference), font.Codes);
            }).ToDictionary(font => font.Font, font => (font.Name, font.Codes));
        Assert.Equal(2, fontResources.Count);

        var content = new StringBuilder();
        var x = 70.0;
        for (var i = 0; i < fragments.Length; i++)
        {
            var run = Assert.Single(shaped[i].Runs);
            Assert.InRange(run.Glyphs.Count, 1, 3);
            var (name, codes) = fontResources[run.Font];
            var glyphs = string.Concat(run.Glyphs.Select(g => codes[(g.Id, g.Text)].ToString("X4", CultureInfo.InvariantCulture)));
            content.Append(CultureInfo.InvariantCulture,
                $"q 60 690 300 70 re W n /Span <</MCID {i}>> BDC BT /{name} 24 Tf {(i % 2 == 0 ? 2 : 0)} Tr 1 0 0 1 {x:0.####} 720 Tm <{glyphs}> Tj ET EMC Q\n");
            x += shaped[i].Width;
        }

        edit.Append(content.ToString());
        edit.Commit(update);
        var classic = PdfFiles.Compact(update.Build().Bytes);
        return typedStream is { } typed ? WordXrefStream(classic, typed) : classic;
    }

    internal static byte[] WordXrefStream(byte[] classic, bool typed, Action<CosDictionary>? change = null, int omitRows = 0)
    {
        var document = CosDocument.Load(classic);
        var xref = (int)document.StartXref;
        var size = document.Size + 1;
        const int width = 7;
        var entries = new byte[size * width];
        BinaryPrimitives.WriteUInt16BigEndian(entries.AsSpan(5), 65535);
        foreach (var id in document.ObjectIds.Append(new CosObjectId(size - 1, 0)))
        {
            // Each object was written at the start of a line by CosCompactWriter.
            var header = Encoding.ASCII.GetBytes(FormattableString.Invariant($"\n{id.Number} 0 obj\n"));
            var offset = id.Number == size - 1 ? xref : classic.AsSpan(0, xref).IndexOf(header) + 1;
            Assert.True(offset > 0);
            var entry = entries.AsSpan(id.Number * width, width);
            entry[0] = 1;
            BinaryPrimitives.WriteInt32BigEndian(entry[1..], offset);
        }

        // PNG Up: each row has a filter byte and the differences from the preceding row.
        var predicted = new byte[(size - omitRows) * (width + 1)];
        for (var row = 0; row < size - omitRows; row++)
        {
            predicted[row * (width + 1)] = 2;
            for (var column = 0; column < width; column++)
                predicted[row * (width + 1) + column + 1] = unchecked((byte)(entries[row * width + column]
                    - (row == 0 ? 0 : entries[(row - 1) * width + column])));
        }

        var dictionary = document.Trailer.Clone().Set("Size", new CosInteger(size))
            .Set("W", CosArray.FromNumbers(1, 4, 2)).Set("Index", CosArray.FromNumbers(0, size))
            .Set("Filter", new CosName("FlateDecode"))
            .Set("DecodeParms", new CosDictionary().Set("Columns", new CosInteger(width)).Set("Predictor", new CosInteger(12)));
        if (typed) dictionary.Set("Type", new CosName("XRef"));
        change?.Invoke(dictionary);
        using var output = new MemoryStream();
        output.Write(classic.AsSpan(0, xref));
        var writer = new CosWriter(output);
        writer.WriteIndirectObject(new CosObjectId(size - 1, 0), new CosStream(dictionary, CosFilters.Deflate(predicted)));
        writer.WriteRaw($"startxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    private static void CreatePages(string path, int count, bool mixed = false, bool empty = false)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            FormattableString.Invariant($"<< /Type /Pages /Count {count} /Kids [{string.Join(' ', Enumerable.Range(0, count).Select(i => FormattableString.Invariant($"{4 + i * 2} 0 R")))}] >>"),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        for (var page = 0; page < count; page++)
        {
            var width = mixed ? 400 + page * 50 : 595;
            var height = mixed ? 300 + page * 80 : 842;
            objects.Add(FormattableString.Invariant($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Rotate {(mixed ? page * 90 : 0)} /Resources << /Font << /F1 3 0 R >> >> /Contents {5 + page * 2} 0 R >>"));
            objects.Add(Stream(empty ? "" : FormattableString.Invariant($"BT /F1 14 Tf 45 220 Td (Corpus page {page + 1}) Tj ET")));
        }
        Write(path, objects);
    }

    private static string Stream(string content, string dictionary = "") =>
        FormattableString.Invariant($"<< {dictionary} /Length {Encoding.Latin1.GetByteCount(content)} >>\nstream\n{content}\nendstream");

    // Follows TestPdfFactory's hand-written objects and computed xref layout; Latin1 also preserves raster bytes.
    private static void Write(string path, List<string> objects)
    {
        using var output = new MemoryStream();
        void Append(string value) => output.Write(Encoding.Latin1.GetBytes(value));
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
        File.WriteAllBytes(path, output.ToArray());
    }
}


