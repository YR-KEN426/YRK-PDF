// Existing tests that inspect content directly continue to use the general COS tokenizer.
global using ContentTokenizer = Yrk.PdfStudio.Core.Pdf.Cos.ContentTokenizer;

using System.Diagnostics;
using System.Text;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Redaction;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("Corpus")]
public sealed class RedactionRobustnessTests : IDisposable
{
    private const string Secret = "PRIVATE-N026";
    private static readonly NormalizedRect Area = new(.35, .35, .6, .3);
    private readonly PdfiumEngine _engine = new();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("yrk-redaction-robustness-");

    public void Dispose()
    {
        _engine.Dispose();
        _folder.Delete(true);
    }

    [Theory]
    [InlineData("/W 24 /H 1 /BPC 8 /CS /G", 24)]
    [InlineData("/Width 8 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceRGB", 24)]
    [InlineData("/W 89 /H 2 /IM true /D [1 0]", 24)]
    public async Task Inline_image_with_ei_in_samples_keeps_pixels_and_removes_actual_text(string header, int length)
    {
        // The bytes after the false EI look like text operators, but are still pixels.
        var samples = Encoding.ASCII.GetBytes(" EI (fake) Tj ".PadRight(length));
        var image = $"BI {header} ID {Encoding.ASCII.GetString(samples)} EI";
        var fixture = new Fixture($"q 15 0 0 15 5 5 cm {image} Q {MarkedText(Secret, 40, 50)}",
            $"/Figure << /ActualText ({Secret}) >> BDC q 15 0 0 15 5 5 cm {image} Q EMC " + Text("KEEP", 5, 25));
        var input = fixture.Build();
        var result = await Redact(input);
        AssertSecretAbsent(result.Output);
        Assert.Empty(result.ImagePages);
        var output = CosDocument.Load(result.Output);
        foreach (var page in output.GetPages())
            Assert.Contains(image, Encoding.Latin1.GetString(new CosPageEdit(output, page).ReadContent()), StringComparison.Ordinal);
        await AssertUnchanged(input, result.Output, 1);
        await AssertRedacted(result.Output);
    }

    [Fact]
    public async Task Inline_image_samples_cannot_mark_an_unused_form_as_painted()
    {
        var image = "BI /W 24 /H 1 /BPC 8 /CS /G ID " + " EI /X Do ".PadRight(24) + " EI";
        var fixture = new Fixture("/X Do", $"q 15 0 0 15 5 5 cm {image} Q " + Text("KEEP", 5, 25));
        fixture.Resources["XObject"] = new CosDictionary().Set("X", fixture.Form(MarkedText(Secret, 40, 50), fixture.Resources.Clone()));
        var input = fixture.Build();
        var result = await Redact(input);
        AssertSecretAbsent(result.Output);
        await AssertUnchanged(input, result.Output, 1);
        await AssertRedacted(result.Output);
    }

    [Fact]
    public async Task Named_inline_image_samples_cannot_mark_an_unused_form_as_painted()
    {
        var image = "BI /W 8 /H 1 /BPC 8 /CS /CS0 ID " + " EI /X Do ".PadRight(24) + " EI";
        var fixture = new Fixture("/X Do", $"q 15 0 0 15 5 5 cm {image} Q " + Text("KEEP", 5, 25));
        fixture.Resources["ColorSpace"] = new CosDictionary().Set("CS0", new CosArray([
            new CosName("CalRGB"), new CosDictionary().Set("WhitePoint", CosArray.FromNumbers(.95047, 1, 1.08883))]));
        fixture.Resources["XObject"] = new CosDictionary().Set("X", fixture.Form(MarkedText(Secret, 40, 50), fixture.Resources.Clone()));
        var input = fixture.Build();
        var document = CosDocument.Load(input);
        var resources = document.Resolve(document.GetPages()[1].Resources) as CosDictionary;
        var operations = Yrk.PdfStudio.Core.Pdf.Redaction.ContentTokenizer.Parse(Encoding.ASCII.GetBytes(image),
            name => Yrk.PdfStudio.Core.Pdf.Redaction.ContentTokenizer.ResolveNamedColorSpaceComponents(document, resources, name));
        Assert.Equal("BI", Assert.Single(operations).Operator);
        Assert.Equal(image.Length, operations[0].End);

        var result = await Redact(input);
        AssertSecretAbsent(result.Output);
        await AssertUnchanged(input, result.Output, 1);
        await AssertRedacted(result.Output);
    }

    [Fact]
    public void Unknown_named_inline_image_color_space_preserves_ei_scan()
    {
        var document = CosDocument.Load(new Fixture("").Build());
        var resources = document.Resolve(document.GetPages()[0].Resources) as CosDictionary;
        var image = Encoding.ASCII.GetBytes("BI /W 8 /H 1 /BPC 8 /CS /CS0 ID " + " EI /X Do ".PadRight(24) + " EI Q");
        var operations = Yrk.PdfStudio.Core.Pdf.Redaction.ContentTokenizer.Parse(image,
            name => Yrk.PdfStudio.Core.Pdf.Redaction.ContentTokenizer.ResolveNamedColorSpaceComponents(document, resources, name));
        Assert.Equal(["BI", "Do", "EI", "Q"], operations.Select(op => op.Operator));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void Invalid_or_oversized_inline_image_components_preserve_ei_scan(int components)
    {
        var image = Encoding.ASCII.GetBytes("BI /W 2147483647 /H 1 /BPC 16 /CS /CS0 ID  EI /X Do EI");
        var operations = Yrk.PdfStudio.Core.Pdf.Redaction.ContentTokenizer.Parse(image, _ => components);
        Assert.Equal(["BI", "Do", "EI"], operations.Select(op => op.Operator));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shared_contents_with_different_xobjects_cleans_only_the_nontext_span(bool markedPageSharesStream)
    {
        const string replacement = "RETAINED-REPLACEMENT";
        var fixture = new Fixture(MarkedText(Secret, 40, 50),
            $"/Span << /ActualText ({replacement}) >> BDC /X Do EMC", "");
        fixture.Pages[2]["Contents"] = fixture.Pages[1]["Contents"];
        fixture.Pages[1]["Resources"] = fixture.Resources.Clone().Set("XObject", new CosDictionary()
            .Set("X", fixture.Form("5 5 20 20 re f", new CosDictionary())));
        fixture.Pages[2]["Resources"] = fixture.Resources.Clone().Set("XObject", new CosDictionary()
            .Set("X", fixture.Form(Text(replacement, 5, 25), fixture.Resources.Clone())));
        if (markedPageSharesStream)
        {
            fixture.Pages[0]["Contents"] = fixture.Pages[1]["Contents"];
            fixture.Pages[0]["Resources"] = fixture.Resources.Clone().Set("XObject", new CosDictionary()
                .Set("X", fixture.Form(MarkedText(Secret, 40, 50), fixture.Resources.Clone())));
        }
        var input = fixture.Build();
        var result = await Redact(input);
        var output = CosDocument.Load(result.Output);
        string Content(int index) => Encoding.Latin1.GetString(new CosPageEdit(output, output.GetPages()[index]).ReadContent());
        Assert.DoesNotContain(replacement, Content(1), StringComparison.Ordinal);
        Assert.Contains(replacement, Content(2), StringComparison.Ordinal);
        Assert.DoesNotContain(replacement, Content(0), StringComparison.Ordinal);
        AssertSecretAbsent(result.Output);
        await AssertUnchanged(input, result.Output, 1);
        await AssertUnchanged(input, result.Output, 2);
        await AssertRedacted(result.Output);
    }

    [Fact]
    public async Task Repeated_form_at_same_position_reuses_the_redacted_form()
    {
        var fixture = new Fixture(string.Concat(Enumerable.Repeat("/X Do\n", 40)), Text("KEEP", 5, 25));
        fixture.Resources["XObject"] = new CosDictionary().Set("X", fixture.Form(MarkedText(Secret, 40, 50), fixture.Resources.Clone()));
        var input = fixture.Build();
        // An incremental first pass exposes redundant copies which final compaction would hide.
        var first = PdfRedactor.RemoveContent(input, new Dictionary<int, IReadOnlyList<NormalizedRect>> { [0] = [Area] });
        var incremental = CosDocument.Load(first.Output);
        Assert.Equal(2, incremental.ObjectIds.Select(incremental.GetObject).OfType<CosStream>()
            .Count(s => (s.Dictionary["Subtype"] as CosName)?.Value == "Form"));
        var result = await Redact(input);
        Assert.Empty(result.ImagePages);
        AssertSecretAbsent(result.Output);
        await AssertUnchanged(input, result.Output, 1);
        await AssertRedacted(result.Output);
    }

    [Fact]
    public async Task Repeated_form_at_different_positions_cannot_restore_removed_text()
    {
        // Each call intersects a different part of the same form.
        var fixture = new Fixture("q 1 0 0 1 0 0 cm /X Do Q q 1 0 0 1 40 0 cm /X Do Q", Text("KEEP", 5, 25));
        fixture.Resources["XObject"] = new CosDictionary().Set("X", fixture.Form(
            MarkedText("LEFT", 5, 50) + " " + MarkedText("RIGHT", 45, 50), fixture.Resources.Clone()));
        var input = fixture.Build();
        var result = await PdfRedactor.RedactAsync(input, [new PdfRedactionArea(0, new NormalizedRect(.42, .35, .28, .3))], _engine);
        Assert.Equal([0], result.ImagePages);
        await using var after = await Open(result.Output);
        Assert.Empty((await after.GetTextInAreaAsync(0, new NormalizedRect(.42, .35, .28, .3))).Trim());
        // The original form must not survive as a resource on either page.
        AssertSecretAbsent(result.Output, "LEFT");
        AssertSecretAbsent(result.Output, "RIGHT");
        await AssertUnchanged(input, result.Output, 1);
        await CheckPdf(result.Output);
    }

    private static string Text(string text, int x, int y) => $"BT /F1 4 Tf {x} {y} Td ({text}) Tj ET";

    private static string MarkedText(string text, int x, int y) => $"/Span << /ActualText ({text}) >> BDC {Text(text, x, y)} EMC";

    private Task<PdfRedactionResult> Redact(byte[] input) => PdfRedactor.RedactAsync(input, [new PdfRedactionArea(0, Area)], _engine);

    private async Task<IPdfDocument> Open(byte[] bytes)
    {
        var path = Path.Combine(_folder.FullName, Guid.NewGuid().ToString("N") + ".pdf");
        await File.WriteAllBytesAsync(path, bytes);
        return await _engine.OpenAsync(path);
    }

    private async Task AssertUnchanged(byte[] input, byte[] output, int page)
    {
        await using var before = await Open(input);
        await using var after = await Open(output);
        Assert.Equal((await before.RenderPageAsync(page, 200, 200)).Pixels, (await after.RenderPageAsync(page, 200, 200)).Pixels);
        Assert.Equal(await before.GetPageTextAsync(page), await after.GetPageTextAsync(page));
    }

    private async Task AssertRedacted(byte[] output)
    {
        await using var after = await Open(output);
        Assert.DoesNotContain(Secret, await after.GetPageTextAsync(0), StringComparison.Ordinal);
        Assert.Empty((await after.GetTextInAreaAsync(0, Area)).Trim());
        await CheckPdf(output);
    }

    private static void AssertSecretAbsent(byte[] bytes, string secret = Secret)
    {
        var document = CosDocument.Load(bytes);
        Assert.Null(document.Trailer["Prev"]);
        void Check(string text)
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
            Assert.DoesNotContain(Convert.ToHexString(Encoding.ASCII.GetBytes(secret)), text, StringComparison.OrdinalIgnoreCase);
        }
        Check(Encoding.Latin1.GetString(bytes));
        foreach (var stream in document.ObjectIds.Select(document.GetObject).OfType<CosStream>())
            Check(Encoding.Latin1.GetString(CosFilters.Decode(stream, document.Resolve)));
    }

    private async Task CheckPdf(byte[] bytes)
    {
        // qpdf is an optional local interop tool, not a runtime dependency of the tests.
        var qpdf = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(dir => Path.Combine(dir.Trim('"'), "qpdf.exe")).FirstOrDefault(File.Exists);
        if (qpdf is null) return;
        var path = Path.Combine(_folder.FullName, Guid.NewGuid().ToString("N") + ".pdf");
        await File.WriteAllBytesAsync(path, bytes);
        using var process = Process.Start(new ProcessStartInfo(qpdf) { ArgumentList = { "--check", path }, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true })!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, (await stdout) + (await stderr));
    }

    private sealed class Fixture
    {
        private readonly CosNewDocument _document = new();
        private readonly CosReference _root;
        public CosDictionary Resources { get; } = new();
        public List<CosDictionary> Pages { get; } = [];

        public Fixture(params string[] contents)
        {
            var pages = new CosDictionary().Set("Type", new CosName("Pages"))
                .Set("Count", new CosInteger(contents.Length)).Set("MediaBox", CosArray.FromNumbers(0, 0, 100, 100));
            var parent = _document.Add(pages);
            _root = _document.Add(new CosDictionary().Set("Type", new CosName("Catalog")).Set("Pages", parent));
            Resources["Font"] = new CosDictionary().Set("F1", new CosDictionary().Set("Type", new CosName("Font"))
                .Set("Subtype", new CosName("Type1")).Set("BaseFont", new CosName("Helvetica"))
                .Set("FirstChar", new CosInteger(32)).Set("LastChar", new CosInteger(126))
                .Set("Widths", new CosArray(Enumerable.Range(32, 95).Select(_ => new CosInteger(600)))));
            var shared = _document.Add(Resources);
            var kids = new CosArray();
            foreach (var content in contents)
            {
                var page = new CosDictionary().Set("Type", new CosName("Page")).Set("Parent", parent)
                    .Set("Resources", shared).Set("Contents", _document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(content))));
                Pages.Add(page);
                kids.Items.Add(_document.Add(page));
            }
            pages["Kids"] = kids;
        }

        public CosReference Form(string content, CosDictionary resources) => _document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(content),
            new CosDictionary().Set("Type", new CosName("XObject")).Set("Subtype", new CosName("Form"))
                .Set("BBox", CosArray.FromNumbers(0, 0, 100, 100)).Set("Resources", resources)));

        public byte[] Build() => _document.Build(_root);
    }
}
