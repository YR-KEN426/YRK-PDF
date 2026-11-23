using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.PdfStudio.Core.Tests;

[CollectionDefinition("Corpus", DisableParallelization = true)]
public sealed class CorpusCollection;

[Collection("Corpus")]
public sealed class CorpusRoundTripTests : IDisposable
{
    private readonly PdfiumEngine _engine = new();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("yrk-corpus-");

    [Theory]
    [InlineData("scan")]
    [InlineData("word-like")]
    [InlineData("signed")]
    [InlineData("password")]
    [InlineData("mixed-pages")]
    [InlineData("thai")]
    [InlineData("form")]
    public async Task Corpus_preserves_pages_geometry_rotation_and_text(string name) => await RoundTripAsync(name);

    private sealed class LargeCorpusFactAttribute : FactAttribute
    {
        public LargeCorpusFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("YRK_CORPUS_LARGE") != "1" && Environment.GetEnvironmentVariable("YRK_PERF") != "1")
                Skip = "Set YRK_CORPUS_LARGE=1 or YRK_PERF=1 for the 500-page round trip.";
        }
    }

    [LargeCorpusFact]
    public async Task Large_corpus_preserves_all_500_pages() => await RoundTripAsync("large-500");

    private async Task RoundTripAsync(string name)
    {
        var sample = await CorpusPdfFactory.CreateAsync(name, _folder.FullName, _engine);
        var saved = Path.Combine(_folder.FullName, name + "-saved.pdf");
        var texts = new List<string>();
        PdfPageSize[] sizes;
        (string Name, PdfFormFieldType Type, string Value)[] fields = [];
        if (name == "signed") AssertSignature(sample.Path);
        if (sample.Password is not null)
        {
            await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => _engine.OpenAsync(sample.Path));
            await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => _engine.OpenAsync(sample.Path, "wrong"));
        }
        await using (var document = await _engine.OpenAsync(sample.Path, sample.Password))
        {
            Assert.Equal(sample.Pages, document.PageCount);
            sizes = document.PageSizes.ToArray();
            for (var page = 0; page < document.PageCount; page++) texts.Add(await document.GetPageTextAsync(page));
            if (name == "scan")
            {
                Assert.All(texts, text => Assert.Equal("", text));
                var bitmap = await document.RenderPageAsync(0, 120, 168);
                Assert.Contains(bitmap.Pixels.Where((_, index) => index % 4 != 3), value => value < 100);
            }
            else if (name == "thai") Assert.Contains(CorpusPdfFactory.ThaiText, texts[0], StringComparison.Ordinal);
            else Assert.Contains(sample.Query, string.Join('\n', texts), StringComparison.OrdinalIgnoreCase);
            if (name is "word-like" or "thai")
                Assert.Contains("/FontFile2", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(sample.Path)), StringComparison.Ordinal);
            if (name == "form")
            {
                Assert.True(document.HasForm);
                fields = (await document.GetFormFieldsAsync(0)).Select(f => (f.Name, f.Type, f.Value)).ToArray();
                Assert.Equal(4, fields.Length);
            }
            // User-facing Save As uses IPdfDocument.SaveAsync, including incremental signed saves.
            await document.SaveAsync(saved);
        }
        if (sample.Password is not null)
        {
            await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => _engine.OpenAsync(saved));
            await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => _engine.OpenAsync(saved, "wrong"));
        }
        await using var reopened = await _engine.OpenAsync(saved, sample.Password);
        Assert.Equal(sample.Pages, reopened.PageCount);
        Assert.Equal(sizes, reopened.PageSizes.ToArray());
        for (var page = 0; page < reopened.PageCount; page++) Assert.Equal(texts[page], await reopened.GetPageTextAsync(page));
        // IPdfDocument exposes displayed sizes, so also compare raw /Rotate and boxes with the existing parser.
        var before = Geometry(sample.Path, sample.Password);
        Assert.Equal(before, Geometry(saved, sample.Password));
        if (name == "mixed-pages")
        {
            Assert.Equal(new[] { 0, 90, 180, 270 }, before.Select(p => p.Rotation));
            Assert.Equal(4, sizes.Distinct().Count());
        }
        if (name == "form")
            Assert.Equal(fields, (await reopened.GetFormFieldsAsync(0)).Select(f => (f.Name, f.Type, f.Value)).ToArray());
        if (name == "signed") AssertSignature(saved);
        if (sample.Password is not null) Assert.True(reopened.IsEncrypted);
    }

    private static (int Rotation, double X0, double Y0, double X1, double Y1)[] Geometry(string path, string? password) =>
        CosDocument.Load(File.ReadAllBytes(path), password).GetPages().Select(page =>
            (page.Rotate, page.CropBox.X0, page.CropBox.Y0, page.CropBox.X1, page.CropBox.Y1)).ToArray();

    private static void AssertSignature(string path)
    {
        var signature = Assert.Single(PdfSignatureVerifier.Verify(File.ReadAllBytes(path), new PdfVerifyOptions(CheckRevocation: false)));
        Assert.True(signature.IsIntact);
        Assert.Equal("Corpus Test Signer", signature.SignerName);
    }

    public void Dispose()
    {
        _engine.Dispose();
        _folder.Delete(recursive: true);
    }
}

