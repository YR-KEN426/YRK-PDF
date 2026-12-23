// Existing tests that inspect content directly continue to use the general COS tokenizer.
global using ContentTokenizer = Yrk.PdfStudio.Core.Pdf.Cos.ContentTokenizer;

using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Redaction;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("Corpus")]
public sealed class RedactionRobustnessTests(Xunit.Abstractions.ITestOutputHelper testOutput) : IDisposable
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
    [InlineData("() (ABC) Tj")]
    [InlineData("(ABC) '")]
    [InlineData("0 0 (ABC) \"")]
    [InlineData("[(ABC)] TJ")]
    public async Task Fontless_text_operators_do_not_draw_or_keep_actual_text(string show)
    {
        var fixture = new Fixture($"BT 5 25 Td {show} ET", $"BT /Missing 8 Tf 5 25 Td {show} ET",
            $"/Span << /ActualText ({Secret}) >> BDC BT 5 25 Td {show} ET EMC",
            $"/Span << /ActualText (Replacement) >> BDC BT /Missing 8 Tf 5 25 Td {show} ET EMC");
        var input = fixture.Build();
        await using var pdf = await Open(input);
        Assert.Empty((await pdf.GetPageTextAsync(0)).Trim());
        Assert.Contains("ABC", await pdf.GetPageTextAsync(1), StringComparison.Ordinal);
        var document = CosDocument.Load(input);
        MarkedContentCleaner.Clean(document);
        AssertSecretAbsent(CosCompactWriter.Write(document));
        Assert.Contains("Replacement", Encoding.Latin1.GetString(new CosPageEdit(document, document.GetPages()[3]).ReadContent()));
    }

    [Fact]
    public async Task Font_state_is_saved_restored_and_set_by_extgstate()
    {
        var fixture = new Fixture($"q BT /F1 8 Tf ET Q /Span << /ActualText ({Secret}) >> BDC BT 5 25 Td (ABC) Tj ET EMC",
            "/GS gs q Q /Span << /ActualText (Replacement) >> BDC BT 5 25 Td (ABC) Tj ET EMC");
        var fonts = (CosDictionary)fixture.Resources["Font"]!;
        fixture.Resources["ExtGState"] = new CosDictionary().Set("GS", new CosDictionary()
            .Set("Font", new CosArray([fixture.Add(fonts["F1"]!), new CosInteger(8)])));
        var input = fixture.Build();
        await using var pdf = await Open(input);
        Assert.Empty((await pdf.GetPageTextAsync(0)).Trim());
        Assert.Equal("Replacement", (await pdf.GetPageTextAsync(1)).Trim());
        var document = CosDocument.Load(input);
        MarkedContentCleaner.Clean(document);
        AssertSecretAbsent(CosCompactWriter.Write(document));
        Assert.Contains("Replacement", Encoding.Latin1.GetString(new CosPageEdit(document, document.GetPages()[1]).ReadContent()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Form_inherits_font_and_cache_distinguishes_callers(bool setFirst)
    {
        var unset = $"/Span << /ActualText ({Secret}) >> BDC /X Do EMC";
        var set = "BT /F1 8 Tf ET /Span << /ActualText (Replacement) >> BDC /X Do EMC";
        var fixture = new Fixture(setFirst ? set : unset, setFirst ? unset : set);
        var form = fixture.Form("/Span << /ActualText (InsideForm) >> BDC BT 5 25 Td (ABC) Tj ET EMC", null);
        fixture.Resources["XObject"] = new CosDictionary().Set("X", form);
        var input = fixture.Build();
        await using var pdf = await Open(input);
        Assert.Empty((await pdf.GetPageTextAsync(setFirst ? 1 : 0)).Trim());
        Assert.NotEmpty((await pdf.GetPageTextAsync(setFirst ? 0 : 1)).Trim());
        var document = CosDocument.Load(input);
        MarkedContentCleaner.Clean(document);
        AssertSecretAbsent(CosCompactWriter.Write(document));
        Assert.Contains("Replacement", Encoding.Latin1.GetString(new CosPageEdit(document, document.GetPages()[setFirst ? 0 : 1]).ReadContent()));
        Assert.Contains("InsideForm", Encoding.Latin1.GetString(CosFilters.Decode((CosStream)document.Resolve(form)!, document.Resolve)));
    }

    [Fact]
    public void Form_called_only_without_font_loses_its_own_actual_text()
    {
        var fixture = new Fixture("/X Do");
        fixture.Resources["XObject"] = new CosDictionary().Set("X", fixture.Form(
            $"/Span << /ActualText ({Secret}) >> BDC BT (ABC) Tj ET EMC", null));
        var document = CosDocument.Load(fixture.Build());
        MarkedContentCleaner.Clean(document);
        AssertSecretAbsent(CosCompactWriter.Write(document));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Glyph_and_pattern_begin_with_their_own_font_state(bool glyph)
    {
        var fixture = new Fixture("BT /F1 8 Tf ET");
        var content = $"/Span << /ActualText ({Secret}) >> BDC BT (ABC) Tj ET EMC " +
            "/Span << /ActualText (Replacement) >> BDC BT /F1 8 Tf (ABC) Tj ET EMC";
        CosReference reference;
        if (glyph)
        {
            reference = fixture.Glyph(content);
            ((CosDictionary)fixture.Resources["Font"]!)["F3"] = new CosDictionary()
                .Set("Subtype", new CosName("Type3")).Set("CharProcs", new CosDictionary().Set("A", reference));
        }
        else
        {
            reference = fixture.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(content), new CosDictionary()
                .Set("PatternType", new CosInteger(1)).Set("BBox", CosArray.FromNumbers(0, 0, 100, 100))));
            fixture.Resources["Pattern"] = new CosDictionary().Set("P", reference);
        }
        var document = CosDocument.Load(fixture.Build());
        MarkedContentCleaner.Clean(document);
        AssertSecretAbsent(CosCompactWriter.Write(document));
        Assert.Contains("Replacement", Encoding.Latin1.GetString(CosFilters.Decode((CosStream)document.Resolve(reference)!, document.Resolve)));
    }

    [Fact]
    public void Unknown_font_state_keeps_actual_text()
    {
        var fixture = new Fixture("/Unresolved gs /Span << /ActualText (Replacement) >> BDC BT (ABC) Tj ET EMC");
        var document = CosDocument.Load(fixture.Build());
        MarkedContentCleaner.Clean(document);
        Assert.Contains("Replacement", Encoding.Latin1.GetString(new CosPageEdit(document, document.GetPages()[0]).ReadContent()));
    }

    [Fact]
    public async Task Fontless_actual_text_is_removed_by_redaction_on_another_page()
    {
        var fixture = new Fixture(Text("REMOVE", 40, 50),
            $"/Span << /ActualText ({Secret}) >> BDC BT 5 25 Td (ABC) Tj ET EMC " +
            "/Span << /ActualText (Replacement) >> BDC BT /F1 8 Tf 5 25 Td (ABC) Tj ET EMC");
        var input = fixture.Build();
        var result = await Redact(input);
        AssertSecretAbsent(result.Output);
        await AssertUnchanged(input, result.Output, 1);
    }

    [Fact]
    public void Large_untyped_appearance_without_marked_content_has_bounded_allocation()
    {
        // 50 MiB decoded, with 204,800 short pairs of path operators and whitespace.
        const int size = 50 * 1024 * 1024;
        var data = new byte[size];
        Array.Fill(data, (byte)' ');
        for (var i = 0; i < size; i += 256) "0 0 1 1 re f\n"u8.CopyTo(data.AsSpan(i));
        var document = UntypedAppearance(data);
        MarkedContentCleaner.Clean(UntypedAppearance("0 0 1 1 re f"u8.ToArray())); // Warm up.
        var before = GC.GetAllocatedBytesForCurrentThread();
        MarkedContentCleaner.Clean(document);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        testOutput.WriteLine($"Decoded: {size:N0} bytes; cleaner allocated: {allocated:N0} bytes");
        PdfRedactor.PrunePageResources(UntypedAppearance("0 0 1 1 re f"u8.ToArray())); // Warm up resource proof.
        before = GC.GetAllocatedBytesForCurrentThread();
        PdfRedactor.PrunePageResources(document);
        var pruningAllocated = GC.GetAllocatedBytesForCurrentThread() - before;
        testOutput.WriteLine($"Resource proof allocated: {pruningAllocated:N0} bytes");
        Assert.True(allocated < size + 8 * 1024 * 1024, $"Allocated {allocated:N0} bytes");
        Assert.True(pruningAllocated < size + 8 * 1024 * 1024, $"Resource proof allocated {pruningAllocated:N0} bytes");
    }

    [Fact]
    public void Large_untyped_appearance_requiring_parse_fails_closed()
    {
        var data = new byte[5 * 1024 * 1024];
        Array.Fill(data, (byte)' ');
        Encoding.ASCII.GetBytes($"/Span << /ActualText ({Secret}) >> BDC 0 0 1 1 re f EMC").CopyTo(data.AsSpan(data.Length - 128));
        Assert.Throws<PdfException>(() => MarkedContentCleaner.Clean(UntypedAppearance(data)));
    }

    [Fact]
    public void Small_unreadable_untyped_appearance_does_not_stop_cleaning()
    {
        var document = UntypedAppearance("(ABC) Tj"u8.ToArray());
        var appearance = document.ObjectIds.Select(id => document.GetObject(id)).OfType<CosStream>()
            .Single(stream => stream.Dictionary["BBox"] is not null);
        appearance.Dictionary["Filter"] = new CosName("NoSuchFilter");

        Assert.Null(Record.Exception(() => MarkedContentCleaner.Clean(document)));
    }

    [Fact]
    public void Large_untyped_appearance_with_resource_use_cannot_prove_page_resources()
    {
        var data = new byte[5 * 1024 * 1024];
        Array.Fill(data, (byte)' ');
        "/X Do"u8.CopyTo(data.AsSpan(data.Length - 128));
        Assert.Throws<PdfUnverifiedResourcesException>(() => PdfRedactor.PrunePageResources(UntypedAppearance(data, withXObject: true)));
    }

    private static CosDocument UntypedAppearance(byte[] content, bool withXObject = false)
    {
        var fixture = new Fixture("");
        if (withXObject)
            fixture.Resources["XObject"] = new CosDictionary().Set("X", fixture.Form("0 0 1 1 re f", null));
        var appearance = fixture.Add(new CosStream(new CosDictionary().Set("BBox", CosArray.FromNumbers(0, 0, 10, 10)), content));
        fixture.Pages[0]["Annots"] = new CosArray([fixture.Add(new CosDictionary().Set("Subtype", new CosName("Widget"))
            .Set("Rect", CosArray.FromNumbers(0, 0, 10, 10)).Set("AP", new CosDictionary().Set("N", appearance)))]);
        var document = CosDocument.Load(fixture.Build());
        foreach (var id in document.ObjectIds) document.GetObject(id); // Measure inspection, not lazy COS loading.
        return document;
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
        Assert.False(operations[0].InlineImageEndCertain);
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
        Assert.False(operations[0].InlineImageEndCertain);
    }

    [Theory]
    [InlineData("AHx", "ASCIIHexDecode")]
    [InlineData("A85", "ASCII85Decode")]
    [InlineData("RL", "RunLengthDecode")]
    [InlineData("Fl", "FlateDecode")]
    [InlineData("LZW", "LZWDecode")]
    [InlineData("DCT", "DCTDecode")]
    public void Filtered_inline_image_ignores_false_ei(string abbreviation, string fullName)
    {
        var encoded = EncodedImage(abbreviation);
        Assert.Contains(" EI /X Do ", Encoding.Latin1.GetString(encoded), StringComparison.Ordinal);
        foreach (var filter in new[] { $"/{abbreviation}", $"/{fullName}", $"[/{fullName} /CCITTFaxDecode]" })
        {
            byte[] image = [.. Encoding.ASCII.GetBytes($"BI /W 24 /H 1 /BPC 8 /CS /G /F {filter} ID "),
                .. encoded, .. " EI"u8];
            var operations = Yrk.PdfStudio.Core.Pdf.Redaction.ContentTokenizer.Parse([.. image, .. " Q"u8]);
            Assert.Equal(["BI", "Q"], operations.Select(op => op.Operator));
            Assert.True(operations[0].InlineImageEndCertain);
            Assert.Equal(image.Length, operations[0].End);
        }
    }

    [Theory]
    [InlineData("RL")]
    [InlineData("Fl")]
    [InlineData("LZW")]
    [InlineData("DCT")]
    [InlineData("AHx")]
    [InlineData("A85")]
    public void Filtered_inline_image_without_complete_end_is_uncertain(string filter)
    {
        var encoded = EncodedImage(filter);
        var header = Encoding.ASCII.GetBytes($"BI /W 24 /H 1 /BPC 8 /CS /G /F /{filter} ID ");
        var operations = Yrk.PdfStudio.Core.Pdf.Redaction.ContentTokenizer.Parse(
            [.. header, .. encoded[..^1]], stopOnUncertain: true);
        Assert.False(Assert.Single(operations).InlineImageEndCertain);
    }

    [Fact]
    public void Flate_inline_image_requires_valid_checksum_and_no_trailing_bytes()
    {
        var encoded = EncodedImage("Fl");
        var corrupt = encoded.ToArray();
        corrupt[^1] ^= 1;
        foreach (byte[] payload in new[] { corrupt, encoded[..^1], [.. encoded, (byte)'x'] })
        {
            var operations = Yrk.PdfStudio.Core.Pdf.Redaction.ContentTokenizer.Parse(
                [.. "BI /F /Fl ID "u8, .. payload, .. " EI Q"u8], stopOnUncertain: true);
            Assert.False(Assert.Single(operations).InlineImageEndCertain);
        }
    }

    [Theory]
    [InlineData("/F /AHx /F /CCF")]
    [InlineData("/F /AHx /Filter /CCITTFaxDecode")]
    public void Conflicting_inline_image_filter_fields_are_uncertain(string fields)
    {
        var image = Encoding.ASCII.GetBytes($"BI {fields} ID 00> EI Q");
        var operations = Yrk.PdfStudio.Core.Pdf.Redaction.ContentTokenizer.Parse(image);
        Assert.False(operations[0].InlineImageEndCertain);
    }

    private static byte[] EncodedImage(string filter)
    {
        var fake = " EI /X Do "u8.ToArray();
        switch (filter)
        {
            case "AHx": return [.. "00"u8, .. fake, .. "00>"u8];
            case "A85": return [.. "!!!!!"u8, .. fake, .. "!!!!~>"u8];
            case "RL":
                // The embedded EOD byte is part of a literal packet.
                return [(byte)(fake.Length + 1), 128, .. fake, 32, 128];
            case "Fl":
                using (var output = new MemoryStream())
                {
                    using (var zlib = new ZLibStream(output, CompressionLevel.NoCompression, leaveOpen: true))
                        zlib.Write(fake);
                    return output.ToArray();
                }
            case "LZW":
                // Prime the 9-bit dictionary, then emit codes whose packed bytes contain the false EI.
                int[] codes = [256, .. Enumerable.Repeat(0, 90), 2, 8, 338, 144, 47, 176, 129, 35, 242, 0, 257];
                var packed = new byte[(codes.Length * 9 + 7) / 8];
                var bit = 0;
                foreach (var code in codes)
                    for (var shift = 8; shift >= 0; shift--, bit++)
                        packed[bit / 8] |= (byte)(((code >> shift) & 1) << (7 - bit % 8));
                return packed;
            case "DCT":
                // A JPEG application segment may contain arbitrary bytes, even a false EOI.
                return [0xff, 0xd8, 0xff, 0xe1, 0, (byte)(fake.Length + 4), 0xff, 0xd9, .. fake, 0xff, 0xd9];
            default: throw new ArgumentOutOfRangeException(nameof(filter));
        }
    }

    [Theory]
    [InlineData("/CS /Unknown")]
    [InlineData("/CS /G /F /CCF")]
    public async Task Uncertain_inline_image_rasterizes_even_outside_redaction(string fields)
    {
        var image = $"BI /W 24 /H 1 /BPC 8 {fields} ID " + " EI /X Do ".PadRight(24) + " EI";
        var fixture = new Fixture(
            $"/Figure /Shared BDC q 15 0 0 15 5 5 cm {image} Q EMC {MarkedText(Secret, 40, 50)}",
            Text("KEEP", 5, 25));
        fixture.Resources["Properties"] = new CosDictionary().Set("Shared",
            new CosDictionary().Set("ActualText", CosString.FromText(Secret)));
        var result = await Redact(fixture.Build());
        Assert.Equal([0], result.ImagePages);
        AssertSecretAbsent(result.Output);
        await AssertRedacted(result.Output);
    }

    [Fact]
    public async Task Shared_image_content_with_different_color_spaces_rasterizes_both_scopes()
    {
        var image = "BI /W 8 /H 1 /BPC 8 /CS /CS0 ID " + "         EI /X Do ".PadRight(24) + " EI";
        var fixture = new Fixture(MarkedText(Secret, 40, 50),
            $"/Figure << /ActualText ({Secret}) >> BDC q 15 0 0 15 5 5 cm {image} Q EMC", "");
        fixture.Pages[2]["Contents"] = fixture.Pages[1]["Contents"];
        fixture.Pages[1]["Resources"] = fixture.Resources.Clone().Set("ColorSpace",
            new CosDictionary().Set("CS0", new CosName("DeviceGray")));
        fixture.Pages[2]["Resources"] = fixture.Resources.Clone().Set("ColorSpace",
            new CosDictionary().Set("CS0", new CosName("DeviceRGB")));
        var input = fixture.Build();
        var document = CosDocument.Load(input);
        foreach (var components in new[] { 1, 3 })
        {
            var operations = Yrk.PdfStudio.Core.Pdf.Redaction.ContentTokenizer.Parse(
                Encoding.ASCII.GetBytes(image), _ => components);
            Assert.True(operations[0].InlineImageEndCertain);
            Assert.Equal(components == 3 ? image.Length : image.IndexOf(" EI /X", StringComparison.Ordinal) + 3,
                operations[0].End);
        }
        Assert.Equal([1, 2], MarkedContentCleaner.FindUncertainPages(document).Order());
        var result = await Redact(input);
        Assert.Equal([1, 2], result.ImagePages);
        AssertSecretAbsent(result.Output);
        await AssertRedacted(result.Output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Form_and_type3_glyph_use_callers_color_space(bool glyph)
    {
        var image = "BI /W 8 /H 1 /BPC 8 /CS /CS0 ID " + " EI (fake) Tj ".PadRight(24) + " EI";
        var fixture = new Fixture(glyph ? "" : "/X Do");
        fixture.Resources["ColorSpace"] = new CosDictionary().Set("CS0", new CosName("DeviceRGB"));
        var content = $"/Figure << /ActualText ({Secret}) >> BDC {image} EMC";
        if (glyph)
        {
            var font = new CosDictionary().Set("Subtype", new CosName("Type3"))
                .Set("CharProcs", new CosDictionary().Set("A", fixture.Glyph(content)));
            ((CosDictionary)fixture.Resources["Font"]!)["F3"] = font;
        }
        else
        {
            fixture.Resources["XObject"] = new CosDictionary().Set("X", fixture.Form(content, null));
        }

        var document = CosDocument.Load(fixture.Build());
        Assert.Empty(MarkedContentCleaner.FindUncertainPages(document));
        MarkedContentCleaner.Clean(document);
        AssertSecretAbsent(CosCompactWriter.Write(document));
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

        public CosReference Form(string content, CosDictionary? resources)
        {
            var dictionary = new CosDictionary().Set("Type", new CosName("XObject")).Set("Subtype", new CosName("Form"))
                .Set("BBox", CosArray.FromNumbers(0, 0, 100, 100));
            dictionary["Resources"] = resources;
            return _document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(content), dictionary));
        }

        public CosReference Glyph(string content) => _document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(content)));

        public CosReference Add(CosObject value) => _document.Add(value);

        public byte[] Build() => _document.Build(_root);
    }
}
