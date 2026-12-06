using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;

namespace Yrk.PdfStudio.Core.Tests;

/// <summary>B-049: object 3 has two bodies, distinguished by their page widths (200 and 400 points).</summary>
public sealed class CosDamagedXrefTests
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [DllImport("pdfium", CallingConvention = CallingConvention.Cdecl)]
    private static extern int FPDF_DocumentHasValidCrossReferenceTable(IntPtr document);

    // qpdf 12.4.2 reports a wrong stream size and rebuilds to 400 in every case (exit 3).
    // PDFium skips only an incomplete range and leaves its bytes available for the next range.
    // If that leaves the catalog or /Pages unresolved, PDFium recovers to 400 during document
    // initialization, after the xref load it reports as valid.
    [Theory]
    [InlineData("index-page-row", 200, false)]
    [InlineData("size-short", 200, false)]
    [InlineData("index-complete-then-short", 400, false)]
    [InlineData("index-short-then-complete", 400, false)]
    [InlineData("index-short-no-prev", 400, true)]
    [InlineData("index-short-missing-pages", 400, true)]
    public Task Short_typed_xref_streams_match_Pdfium(string name, int width, bool reconstruct) =>
        AssertMatchesPdfium(name, width, reconstruct, pdfiumReportsValidXref: true);

    // PDFium and qpdf 12.4.2 detect the loop and rebuild to 400. qpdf exits 3.
    [Theory]
    [InlineData("prev-self")]
    [InlineData("prev-two")]
    public Task Prev_cycles_reconstruct_like_Pdfium(string name) =>
        AssertMatchesPdfium(name, 400, reconstruct: true, pdfiumReportsValidXref: false);

    // PDFium and qpdf 12.4.2 rebuild to 400 when /XRefStm points at either ordinary object.
    // qpdf reports "xref not found" and exits 3.
    [Theory]
    [InlineData("hybrid-object")]
    [InlineData("hybrid-stream")]
    public Task Invalid_hybrid_targets_reconstruct_like_Pdfium(string name) =>
        AssertMatchesPdfium(name, 400, reconstruct: true, pdfiumReportsValidXref: false);

    // PDFium uses the untyped stream to fill the free table entry. qpdf 12.4.2 reports
    // "xref not found" and fails to recover any pages (exit 2).
    [Fact]
    public Task Complete_untyped_hybrid_stream_fills_the_free_entry_like_Pdfium() =>
        AssertMatchesPdfium("hybrid-untyped-xref", 400, reconstruct: false, pdfiumReportsValidXref: true);

    // PDFium rejects the oversized /Size and rebuilds to 400. qpdf 12.4.2 also rebuilds
    // to 400 after reporting a wrong stream size (exit 3).
    [Theory]
    [InlineData("oversized-index-short")]
    [InlineData("oversized-size-short")]
    public Task Oversized_short_streams_reconstruct_like_Pdfium(string name) =>
        AssertMatchesPdfium(name, 400, reconstruct: true, pdfiumReportsValidXref: false);

    private static async Task AssertMatchesPdfium(string name, int width, bool reconstruct, bool pdfiumReportsValidXref)
    {
        var bytes = CreatePdf(name);
        using var engine = new PdfiumEngine();
        await using var document = await engine.OpenBytesAsync(bytes, name + ".pdf");
        var pdfiumXrefIsValid = await engine.InvokeAsync(
            () => FPDF_DocumentHasValidCrossReferenceTable(((PdfiumDocument)document).Handle) != 0,
            PdfWorkPriority.Interactive, CancellationToken.None);
        Assert.Equal(pdfiumReportsValidXref, pdfiumXrefIsValid);
        var pdfiumWidth = Assert.Single(document.PageSizes).Width;
        Assert.Equal(width, pdfiumWidth);

        var cos = CosDocument.Load(bytes);
        Assert.Equal(reconstruct, cos.WasReconstructed);
        var page = Assert.Single(cos.GetPages());
        Assert.Equal(new CosObjectId(3, 0), page.Id);
        Assert.Equal(pdfiumWidth, page.CropBox.X1 - page.CropBox.X0);
    }

    private static byte[] CreatePdf(string name)
    {
        var pdf = new List<byte>();
        Add("%PDF-1.5\n");
        var catalog = Add("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        var pages = Add("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");
        var oldPage = AddPage(200);
        var baseXref = Add("xref\n0 4\n0000000000 65535 f\r\n");
        foreach (var offset in new[] { catalog, pages, oldPage })
        {
            AddRow(offset);
        }

        Add("trailer\n<< /Size 4 /Root 1 0 R");
        var prevSlot = name == "prev-two" ? Add(" /Prev 0000000000") + " /Prev ".Length : -1;
        EndSection(baseXref);
        var newPage = AddPage(400);
        var latestXref = pdf.Count;
        switch (name)
        {
            case "index-page-row":
                AddXrefStream("[3 2]", [newPage]);
                break;
            case "index-complete-then-short":
                AddXrefStream("[3 1 4 1]", [newPage]);
                break;
            case "index-short-then-complete":
                AddXrefStream("[0 2 3 1]", [newPage]);
                break;
            case "size-short":
                AddXrefStream(null, [null, catalog, pages, newPage]);
                break;
            case "index-short-no-prev":
                AddXrefStream("[1 4]", [catalog, pages, newPage], includePrev: false);
                break;
            case "index-short-missing-pages":
                AddXrefStream("[1 1 2 3]", [catalog, pages, newPage], includePrev: false);
                break;
            case "oversized-index-short":
                AddXrefStream("[1 3 4 999999996]", [catalog, pages, oldPage], size: 1_000_000_000);
                break;
            case "oversized-size-short":
                AddXrefStream(null, [null, catalog, pages, oldPage], size: 1_000_000_000);
                break;
            case "prev-self":
            case "prev-two":
                if (prevSlot >= 0)
                {
                    var digits = Encoding.ASCII.GetBytes(latestXref.ToString("D10", CultureInfo.InvariantCulture));
                    for (var i = 0; i < digits.Length; i++)
                    {
                        pdf[prevSlot + i] = digits[i];
                    }
                }
                AddLatestTable($" /Prev {(prevSlot >= 0 ? baseXref : latestXref)}", includeBase: prevSlot < 0);
                break;
            case "hybrid-object":
            case "hybrid-stream":
                var hidden = name == "hybrid-object"
                    ? Add("4 0 obj\n<< /Example (ordinary dictionary) >>\nendobj\n")
                    : Add("4 0 obj\n<< /Length 3 >>\nstream\nABC\nendstream\nendobj\n");
                latestXref = pdf.Count;
                AddLatestTable($" /Prev {baseXref} /XRefStm {hidden}");
                break;
            case "hybrid-untyped-xref":
                var untyped = Add("4 0 obj\n<< /Length 7 /W [1 4 2] /Index [3 1] /Size 5 >>\nstream\n");
                AddStreamRow(newPage);
                Add("\nendstream\nendobj\n");
                latestXref = pdf.Count;
                AddLatestTable($" /Prev {baseXref} /XRefStm {untyped}", freePage: true);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown xref fixture.");
        }

        return [.. pdf];

        int Add(string value)
        {
            var offset = pdf.Count;
            pdf.AddRange(Encoding.ASCII.GetBytes(value));
            return offset;
        }

        int AddPage(int width) => Add($"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} 200] /Resources << >> >>\nendobj\n");

        void AddRow(int offset) => Add($"{offset:D10} 00000 n\r\n");

        void EndSection(int offset) => Add($" >>\nstartxref\n{offset}\n%%EOF\n");

        void AddLatestTable(string extra, bool includeBase = false, bool freePage = false)
        {
            Add("xref\n");
            if (includeBase)
            {
                Add("0 4\n0000000000 65535 f\r\n");
                AddRow(catalog);
                AddRow(pages);
            }
            else
            {
                Add("3 1\n");
            }

            if (freePage)
                Add("0000000000 00000 f\r\n");
            else
                AddRow(oldPage);
            Add($"trailer\n<< /Size 5 /Root 1 0 R{extra}");
            EndSection(latestXref);
        }

        void AddXrefStream(string? index, int?[] offsets, bool includePrev = true, int size = 5)
        {
            var indexEntry = index is null ? "" : $" /Index {index}";
            var prevEntry = includePrev ? $" /Prev {baseXref}" : "";
            Add($"4 0 obj\n<< /Type /XRef /Length {offsets.Length * 7} /W [1 4 2] /Size {size}{indexEntry} /Root 1 0 R{prevEntry} >>\nstream\n");
            foreach (var offset in offsets)
            {
                AddStreamRow(offset);
            }

            Add($"\nendstream\nendobj\nstartxref\n{latestXref}\n%%EOF\n");
        }

        void AddStreamRow(int? offset)
        {
            if (offset is { } value)
                pdf.AddRange([1, (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value, 0, 0]);
            else
                pdf.AddRange([0, 0, 0, 0, 0, 255, 255]);
        }
    }
}
