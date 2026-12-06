using System.Text;
using Yrk.PdfStudio.Core.Pdf.Cos;

namespace Yrk.PdfStudio.Core.Tests;

/// <summary>
/// B-041: a hybrid file (§7.5.8.4) lists objects both in its classic table and in the stream at /XRefStm.
/// Within one revision the table wins, as PDFium (what the user sees) and qpdf 12.4.2 read it;
/// the stream only fills the table's free placeholders (Word files), and a newer revision wins over both.
/// </summary>
public sealed class CosHybridXrefTests
{
    [Fact]
    public void Table_entry_wins_over_the_hidden_stream_of_the_same_revision()
    {
        var document = CosDocument.Load(Hybrid(update: false));

        Assert.False(document.WasReconstructed);
        Assert.Equal("table", Text(document, 4));
        Assert.Equal("only in stream", Text(document, 5));
        Assert.Equal("table", Text(document, 6));
        Assert.Single(document.GetPages());
    }

    [Fact]
    public void A_newer_revision_wins_over_an_older_hybrid_stream()
    {
        var document = CosDocument.Load(Hybrid(update: true));

        Assert.False(document.WasReconstructed);
        Assert.Equal("newest", Text(document, 4));
        Assert.Equal("only in stream", Text(document, 5));
        Assert.Single(document.GetPages());
    }

    private static string Text(CosDocument document, int number) =>
        Encoding.ASCII.GetString(Assert.IsType<CosString>(document.GetObject(new CosObjectId(number, 0))).Bytes);

    private static byte[] Hybrid(bool update)
    {
        var pdf = new List<byte>();
        var offsets = new Dictionary<string, int>();
        void Add(string text) => pdf.AddRange(Encoding.ASCII.GetBytes(text));
        void Obj(string key, string text)
        {
            offsets[key] = pdf.Count;
            Add(text);
        }

        Add("%PDF-1.5\n");
        Obj("1", "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        Obj("2", "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");
        Obj("3", "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>\nendobj\n");
        Obj("4-table", "4 0 obj\n(table)\nendobj\n");
        Obj("4-stream", "4 0 obj\n(stream)\nendobj\n");
        Obj("5", "5 0 obj\n(only in stream)\nendobj\n");
        Obj("6", "6 0 obj\n(table)\nendobj\n");

        // The hidden stream: objects 4 and 5 (type 1, 4-byte offset, 2-byte generation).
        var entries = new List<byte>();
        foreach (var key in new[] { "4-stream", "5" })
        {
            var offset = offsets[key];
            entries.AddRange([1, (byte)(offset >> 24), (byte)(offset >> 16), (byte)(offset >> 8), (byte)offset, 0, 0]);
        }
        offsets["7"] = pdf.Count;
        Add($"7 0 obj\n<< /Type /XRef /W [1 4 2] /Index [4 2] /Size 8 /Length {entries.Count} >>\nstream\n");
        pdf.AddRange(entries);
        Add("\nendstream\nendobj\n");

        // The classic table: 4 points at the old body, 5 is a free placeholder, 6 is only here.
        var table = pdf.Count;
        Add("xref\n0 8\n0000000000 65535 f\r\n");
        foreach (var key in new[] { "1", "2", "3", "4-table" })
        {
            Add($"{offsets[key]:D10} 00000 n\r\n");
        }
        Add("0000000000 00001 f\r\n");
        Add($"{offsets["6"]:D10} 00000 n\r\n");
        Add($"{offsets["7"]:D10} 00000 n\r\n");
        Add($"trailer\n<< /Size 8 /Root 1 0 R /XRefStm {offsets["7"]} >>\nstartxref\n{table}\n%%EOF\n");

        if (update)
        {
            var newest = pdf.Count;
            Add("4 0 obj\n(newest)\nendobj\n");
            var updateTable = pdf.Count;
            Add($"xref\n4 1\n{newest:D10} 00000 n\r\ntrailer\n<< /Size 8 /Root 1 0 R /Prev {table} >>\nstartxref\n{updateTable}\n%%EOF\n");
        }

        return [.. pdf];
    }
}
