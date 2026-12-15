using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Ocr;
using Yrk.PdfStudio.Core.Pdf.Pdfium;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class OcrThaiSearchTests
{
    [Fact]
    public async Task FindTextAsync_FindsThaiSubstringsWithinOcrLines()
    {
        using var engine = new PdfiumEngine();
        var folder = Directory.CreateTempSubdirectory("yrk-ocr-thai-search-");
        try
        {
            // Synthetic OCR boxes on an A4 page. Short stray fragments bridge neighboring
            // lines in PDFium's text order, as can happen with noisy scan recognition.
            var words = new[]
            {
                Word("รายงานทดสอบระบบสแกนเอกสาร", 240, 339, 1047, 69),
                Word("๑4", 467, 488, 29, 31),
                Word("บริษัท ตัวอย่างสมมติ จำกัด", 240, 493, 828, 62),
                Word("วันที่", 278, 642, 123, 92, spaceAfter: true),
                Word("ธันวาคม", 514, 642, 261, 92, spaceAfter: true),
                Word("๑6", 235, 653, 51, 67),
                Word("การตรวจสอบคุณภาพสินค้า", 438, 807, 825, 102),
                Word("ขบ", 1060, 973, 22, 14),
                Word("๑4", 1057, 984, 30, 28),
                Word("ผลการทดสอบผ่านเกณฑ์ทั้งหมด", 245, 981, 1008, 88),
                Word("ก๋วยเตี๋ยวน้ำใส", 243, 1133, 455, 94, spaceAfter: true)
            };
            var path = Path.Combine(folder.FullName, "searchable.pdf");
            await File.WriteAllBytesAsync(path, PdfOcr.AddTextLayer(BlankPage(), [new OcrPageResult(0, words)]));
            await using var document = await engine.OpenAsync(path);

            var raw = await document.GetPageTextAsync(0);
            Assert.Contains("การตรวจสอบคุณภาพสินค้า", raw, StringComparison.Ordinal);
            Assert.Contains("ผลการทดสอบผ่านเกณฑ์ทั้งหมด", raw, StringComparison.Ordinal);
            Assert.Contains("จำกัด", raw, StringComparison.Ordinal);
            Assert.Single(await document.FindTextAsync(0, "สอบคุณ", PdfSearchOptions.None));

            var missed = new List<string>();
            foreach (var query in new[] { "ตรวจสอบ", "คุณภาพสินค้า", "เกณฑ์", "จำกัด" })
            {
                if ((await document.FindTextAsync(0, query, PdfSearchOptions.None)).Count == 0)
                {
                    missed.Add(query);
                }
            }

            Assert.Empty(missed);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static OcrWord Word(string text, double x, double y, double width, double height, bool spaceAfter = false) =>
        new(text, new(x / 2481, y / 3508, width / 2481, height / 3508), 95, spaceAfter);

    private static byte[] BlankPage()
    {
        var pdf = new CosNewDocument();
        var pages = pdf.Reserve();
        var page = pdf.Add(new CosDictionary().Set("Type", new CosName("Page")).Set("Parent", pages)
            .Set("MediaBox", CosArray.FromNumbers(0, 0, 595.44, 841.92)));
        pdf.Set(pages, new CosDictionary().Set("Type", new CosName("Pages")).Set("Kids", new CosArray([page]))
            .Set("Count", new CosInteger(1)));
        var root = pdf.Add(new CosDictionary().Set("Type", new CosName("Catalog")).Set("Pages", pages));
        return pdf.Build(root);
    }
}
