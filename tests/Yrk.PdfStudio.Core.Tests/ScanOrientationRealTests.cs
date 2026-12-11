using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Scan;
using Xunit.Abstractions;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class ScanOrientationRealTests(ITestOutputHelper output)
{
    internal static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YRK", "EasyPdf", "tessdata");

    [InstalledOsdTheory]
    [InlineData(false, 0, 300)]
    [InlineData(false, 90, 300)]
    [InlineData(false, 180, 300)]
    [InlineData(false, 270, 300)]
    [InlineData(true, 0, 300)]
    [InlineData(true, 90, 300)]
    [InlineData(true, 180, 300)]
    [InlineData(true, 270, 300)]
    [InlineData(false, 180, 150, 36)]
    public void Real_osd_detects_clockwise_correction_for_rendered_text(bool thai, int rotation, int dpi, int fontSize = 45)
    {
        Sta.Run(() =>
        {
            var source = TextPage(thai, dpi, fontSize);
            var processor = new ScanPageProcessor(new WpfImageCodec(), tessdataFolder: DataFolder, log: output.WriteLine);
            // Independent WPF rotation checks the processor's clockwise correction, including quarter turns.
            var image = BitmapSource.Create(source.Bitmap.Width, source.Bitmap.Height, 96, 96,
                PixelFormats.Bgra32, null, source.Bitmap.Pixels, source.Bitmap.Stride);
            var rotated = new TransformedBitmap(image, new RotateTransform(rotation));
            var pixels = new byte[rotated.PixelWidth * rotated.PixelHeight * 4];
            rotated.CopyPixels(pixels, rotated.PixelWidth * 4, 0);
            var page = new ScannedPage(new(rotated.PixelWidth, rotated.PixelHeight, rotated.PixelWidth * 4, pixels), dpi, dpi);
            if (dpi < 300)
                Assert.Null(new TesseractScanOrientationDetector(output.WriteLine).Detect(page.Bitmap, DataFolder, default));
            Assert.Equal((360 - rotation) % 360, processor.DetectReliableOrientation(page));
            Assert.Equal(0, processor.DetectReliableOrientation(page, (360 - rotation) % 360));
            return true;
        });
    }

    [InstalledOsdTheory]
    [InlineData(150)]
    [InlineData(300)]
    public void Real_osd_reports_no_reliable_direction_on_a_blank_page(int dpi)
    {
        var page = ScanSessionTests.Page(dpi * 2, dpi * 3) with { DpiX = dpi, DpiY = dpi };
        var processor = new ScanPageProcessor(new WpfImageCodec(), tessdataFolder: DataFolder, log: output.WriteLine);
        Assert.Null(processor.DetectReliableOrientation(page));
    }

    internal static ScannedPage TextPage(bool thai, int dpi = 300, int fontSize = 45)
    {
        var scale = dpi / 300.0;
        var width = (int)Math.Round(2480 * scale);
        var height = (int)Math.Round(3508 * scale);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            dc.PushTransform(new ScaleTransform(scale, scale));
            var font = new Typeface(thai ? "Leelawadee UI" : "Arial");
            for (var line = 0; line < 36; line++)
            {
                var text = thai
                    ? "เอกสารทดสอบภาษาไทย การสแกนและหมุนหน้ากระดาษให้ถูกต้อง"
                    : "The quick brown fox jumps over the lazy dog. Scanned document testing.";
                if (thai && line % 5 == 0) text = "Thai and English document orientation testing, page number 12345.";
                var formatted = new FormattedText(text, CultureInfo.GetCultureInfo(thai ? "th-TH" : "en-US"),
                    FlowDirection.LeftToRight, font, fontSize, Brushes.Black, 1);
                dc.DrawText(formatted, new Point(140, 160 + line * 82));
            }
        }
        var render = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        render.Render(visual);
        var pixels = new byte[width * height * 4];
        render.CopyPixels(pixels, width * 4, 0);
        return new(new(width, height, width * 4, pixels), dpi, dpi);
    }
}

public sealed class InstalledOsdTheoryAttribute : TheoryAttribute
{
    public InstalledOsdTheoryAttribute()
    {
        if (!File.Exists(Path.Combine(ScanOrientationRealTests.DataFolder, "osd.traineddata")))
            Skip = "osd.traineddata is not installed.";
    }
}
