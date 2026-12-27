using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Security;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class IllustratorTests
{
    internal static byte[] Source(byte[]? original = null)
    {
        var doc = CosDocument.Load(original ?? PageRemovalTests.CreatePdf(false));
        var pages = doc.GetPages();
        Add(doc.Catalog, "catalog");
        Add(pages[0].Dictionary, "kept");
        Add(pages[1].Dictionary, "deleted");
        return CosCompactWriter.Write(doc);

        void Add(CosDictionary owner, string name)
        {
            var data = doc.AddObject(PageRemovalTests.Compressed("AI_SECRET_" + name));
            var illustrator = doc.AddObject(new CosDictionary().Set("Private", data));
            var other = new CosDictionary().Set("Private", new CosName("OTHER_" + name));
            owner["PieceInfo"] = doc.AddObject(new CosDictionary().Set("Illustrator", illustrator).Set("Other", other));
        }
    }

    internal static void Preserved(byte[] bytes)
    {
        var doc = CosDocument.Load(bytes);
        Assert.False(doc.IsLocked);
        var original = CosDocument.Load(Source());
        Assert.Equal(2, doc.GetPages().Count);
        Assert.Equal(Data(original.Catalog, original), Data(doc.Catalog, doc));
        for (var i = 0; i < 2; i++)
            Assert.Equal(Data(original.GetPages()[i].Dictionary, original), Data(doc.GetPages()[i].Dictionary, doc));

        static byte[] Data(CosDictionary owner, CosDocument source)
        {
            var info = Assert.IsType<CosDictionary>(source.Resolve(owner["PieceInfo"]));
            Assert.NotNull(source.Resolve(info["Other"]));
            var ai = Assert.IsType<CosDictionary>(source.Resolve(info["Illustrator"]));
            return Assert.IsType<CosStream>(source.Resolve(ai["Private"])).Data.ToArray();
        }
    }

    internal static void Check(byte[] bytes, string? password = null)
    {
        Assert.Equal(1, PdfPageRemoval.CountRevisions(bytes));
        var doc = CosDocument.Load(bytes, password ?? "");
        Assert.False(doc.IsLocked);
        foreach (var owner in new[] { doc.Catalog, Assert.Single(doc.GetPages()).Dictionary })
        {
            var info = Assert.IsType<CosDictionary>(doc.Resolve(owner["PieceInfo"]));
            Assert.NotNull(doc.Resolve(info["Other"]));
            Assert.Null(info["Illustrator"]);
        }
        foreach (var id in doc.ObjectIds)
        {
            if (doc.GetObject(id) is not CosStream stream) continue;
            var decoded = CosFilters.Decode(stream, doc.Resolve);
            Assert.True(decoded.AsSpan().IndexOf("AI_SECRET_"u8) < 0);
        }
        var raw = PageRemovalTests.RawText(bytes, password);
        Assert.DoesNotContain("AI_SECRET_", raw);
        Assert.DoesNotContain("OTHER_deleted", raw);
        Assert.Contains("OTHER_kept", raw);
        Assert.Contains("OTHER_catalog", raw);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Null_Illustrator_entries_do_not_conflict_with_other_nulls(bool nullApp)
    {
        var doc = CosDocument.Load(Source());
        var info = Assert.IsType<CosDictionary>(doc.Resolve(doc.Catalog["PieceInfo"]));
        if (nullApp) info["Illustrator"] = CosNull.Instance;
        else Assert.IsType<CosDictionary>(doc.Resolve(info["Illustrator"]))["Private"] = CosNull.Instance;
        doc.Catalog["OtherNull"] = CosNull.Instance;
        Check(PdfPageRemoval.Finish(PageRemovalTests.DeleteInCos(CosCompactWriter.Write(doc))));
    }

    [Fact]
    public void Shared_private_stream_blocks_publication()
    {
        var document = CosDocument.Load(Source());
        var info = Assert.IsType<CosDictionary>(document.Resolve(document.Catalog["PieceInfo"]));
        var ai = Assert.IsType<CosDictionary>(document.Resolve(info["Illustrator"]));
        document.Catalog["AlsoReachable"] = ai["Private"];
        var edited = PageRemovalTests.DeleteInCos(CosCompactWriter.Write(document));
        Assert.Throws<PdfException>(() => PdfPageRemoval.Finish(edited));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nested_private_streams_block_only_when_shared(bool shared)
    {
        var document = CosDocument.Load(Source());
        var info = Assert.IsType<CosDictionary>(document.Resolve(document.Catalog["PieceInfo"]));
        var ai = Assert.IsType<CosDictionary>(document.Resolve(info["Illustrator"]));
        var stream = ai["Private"]!;
        // A link back to the page is part of the document, not private data.
        ai["Private"] = new CosDictionary().Set("Parts", new CosArray([stream])).Set("Page", new CosReference(document.GetPages()[0].Id));
        if (shared) document.Catalog["AlsoReachable"] = new CosDictionary().Set("Copy", stream);
        var edited = PageRemovalTests.DeleteInCos(CosCompactWriter.Write(document));
        if (shared) Assert.Throws<PdfException>(() => PdfPageRemoval.Finish(edited));
        else Check(PdfPageRemoval.Finish(edited));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Private_streams_are_found_behind_page_like_dictionaries_and_long_reference_chains(bool pageLike)
    {
        var document = CosDocument.Load(Source());
        var info = Assert.IsType<CosDictionary>(document.Resolve(document.Catalog["PieceInfo"]));
        var ai = Assert.IsType<CosDictionary>(document.Resolve(info["Illustrator"]));
        var stream = ai["Private"]!;
        var part = stream;
        for (var i = 0; !pageLike && i < 40; i++) part = document.AddObject(part);
        var parts = new CosDictionary().Set("Parts", part);
        ai["Private"] = pageLike ? parts.Set("Type", new CosName("Page")) : parts;
        document.Catalog["AlsoReachable"] = stream;
        var edited = PageRemovalTests.DeleteInCos(CosCompactWriter.Write(document));
        Assert.Throws<PdfException>(() => PdfPageRemoval.Finish(edited));
    }

    [Fact]
    public void A_private_dictionary_behind_a_long_reference_chain_blocks_when_shared()
    {
        var document = CosDocument.Load(Source());
        var info = Assert.IsType<CosDictionary>(document.Resolve(document.Catalog["PieceInfo"]));
        var ai = Assert.IsType<CosDictionary>(document.Resolve(info["Illustrator"]));
        CosObject own = document.AddObject(new CosDictionary().Set("Text", CosString.FromText("AI_SECRET_text")));
        document.Catalog["AlsoReachable"] = own;
        for (var i = 0; i < 40; i++) own = document.AddObject(own);
        ai["Private"] = own;
        Assert.Throws<PdfException>(() => PdfPageRemoval.StripIllustrator(CosCompactWriter.Write(document)));
    }

    [Fact]
    public void A_false_page_parent_does_not_hide_private_streams()
    {
        var document = CosDocument.Load(Source());
        var info = Assert.IsType<CosDictionary>(document.Resolve(document.Catalog["PieceInfo"]));
        var ai = Assert.IsType<CosDictionary>(document.Resolve(info["Illustrator"]));
        var hidden = document.AddObject(new CosDictionary().Set("Data", ai["Private"]!));
        ai["Private"] = hidden;
        document.Catalog["AlsoReachable"] = document.Resolve(hidden) is CosDictionary d ? d["Data"] : null;
        document.GetPages()[0].Dictionary["Parent"] = hidden;
        Assert.Throws<PdfException>(() => PdfPageRemoval.StripIllustrator(CosCompactWriter.Write(document)));
    }

    [Fact]
    public void A_private_link_to_the_deleted_page_does_not_block_what_other_pages_share()
    {
        var document = CosDocument.Load(Source());
        var pages = document.GetPages();
        pages[1].Dictionary["Resources"] = document.AddObject(new CosDictionary().Set("XObject",
            new CosDictionary().Set("Shared", pages[0].Dictionary["Contents"]!)));
        var info = Assert.IsType<CosDictionary>(document.Resolve(document.Catalog["PieceInfo"]));
        Assert.IsType<CosDictionary>(document.Resolve(info["Illustrator"]))["Page"] = new CosReference(pages[1].Id);
        Check(PdfPageRemoval.Finish(PageRemovalTests.DeleteInCos(CosCompactWriter.Write(document))));
    }

    [Theory]
    [InlineData("Contents")]
    [InlineData("Resources")]
    public void A_private_stream_does_not_hide_as_the_content_of_a_false_page(string key)
    {
        var document = CosDocument.Load(Source());
        var info = Assert.IsType<CosDictionary>(document.Resolve(document.Catalog["PieceInfo"]));
        var ai = Assert.IsType<CosDictionary>(document.Resolve(info["Illustrator"]));
        document.Catalog["AlsoReachable"] = ai["Private"];
        ai["Private"] = document.AddObject(new CosDictionary().Set("Type", new CosName("Page")).Set(key, ai["Private"]!));
        Assert.Throws<PdfException>(() => PdfPageRemoval.StripIllustrator(CosCompactWriter.Write(document)));
    }

    [Fact]
    public void A_private_stream_that_is_also_an_attachment_of_a_comment_blocks()
    {
        var document = CosDocument.Load(Source());
        var info = Assert.IsType<CosDictionary>(document.Resolve(document.Catalog["PieceInfo"]));
        var ai = Assert.IsType<CosDictionary>(document.Resolve(info["Illustrator"]));
        document.GetPages()[0].Dictionary["Annots"] = new CosArray([document.AddObject(new CosDictionary()
            .Set("Type", new CosName("Annot")).Set("Subtype", new CosName("FileAttachment"))
            .Set("FS", new CosDictionary().Set("EF", new CosDictionary().Set("F", ai["Private"]!))))]);
        ai["Private"] = document.AddObject(new CosDictionary().Set("Type", new CosName("Page")).Set("Contents", ai["Private"]!));
        Assert.Throws<PdfException>(() => PdfPageRemoval.StripIllustrator(CosCompactWriter.Write(document)));
    }

    [Fact]
    public void Private_data_in_the_encryption_dictionary_is_removed()
    {
        var document = CosDocument.Load(PdfSecurity.Protect(Source(), new PdfProtection("reader", "owner", PdfPermissions.All)), "reader");
        document.Crypt!.Dictionary["PieceInfo"] = new CosDictionary().Set("Illustrator",
            new CosDictionary().Set("Private", CosString.FromText("AI_SECRET_encrypt")));
        var input = CosCompactWriter.Write(document, document.Crypt);
        Assert.Contains("AI_SECRET_encrypt", System.Text.Encoding.Latin1.GetString(input));
        var output = PdfPageRemoval.Finish(PageRemovalTests.DeleteInCos(input, password: "reader"), "reader");
        Assert.DoesNotContain("AI_SECRET_encrypt", System.Text.Encoding.Latin1.GetString(output));
        Check(output, "reader");
    }

    [Fact]
    public void A_trailer_entry_the_rewrite_drops_does_not_block()
    {
        var bytes = CosCompactWriter.Write(CosDocument.Load(Source()));
        var document = CosDocument.Load(bytes);
        var info = Assert.IsType<CosDictionary>(document.Resolve(document.Catalog["PieceInfo"]));
        var ai = Assert.IsType<CosDictionary>(document.Resolve(info["Illustrator"]));
        var stream = Assert.IsType<CosReference>(ai["Private"]).Id.Number;
        var text = System.Text.Encoding.Latin1.GetString(bytes);
        var at = text.LastIndexOf("/Root", StringComparison.Ordinal);
        Assert.True(at > text.LastIndexOf("trailer", StringComparison.Ordinal));
        bytes = System.Text.Encoding.Latin1.GetBytes(text.Insert(at, $"/Extension {stream} 0 R "));
        Assert.NotNull(CosDocument.Load(bytes).Trailer["Extension"]);
        var stripped = PdfPageRemoval.StripIllustrator(bytes);
        Assert.DoesNotContain("AI_SECRET_", PageRemovalTests.RawText(stripped));
    }

    [Theory]
    [InlineData("AAA")]
    [InlineData("ZZZ")]
    public void A_piece_dictionary_with_a_second_owner_is_cleaned_in_any_order(string key)
    {
        var document = CosDocument.Load(Source());
        document.Catalog[key] = document.Catalog["PieceInfo"];
        document.GetPages()[0].Dictionary[key] = document.GetPages()[0].Dictionary["PieceInfo"];
        Check(PdfPageRemoval.Finish(PageRemovalTests.DeleteInCos(CosCompactWriter.Write(document))));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("reader")]
    public void Removal_drops_private_streams(string? password)
    {
        var input = Source();
        if (password != null)
            input = PdfSecurity.Protect(input, new PdfProtection(password, "owner", PdfPermissions.All));
        var edited = PageRemovalTests.DeleteInCos(input, password: password);
        foreach (var name in new[] { "catalog", "kept", "deleted" })
            Assert.Contains("AI_SECRET_" + name, PageRemovalTests.RawText(input, password));
        Check(PdfPageRemoval.Finish(edited, password), password);
    }
}
