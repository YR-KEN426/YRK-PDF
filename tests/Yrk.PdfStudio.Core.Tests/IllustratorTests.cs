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
