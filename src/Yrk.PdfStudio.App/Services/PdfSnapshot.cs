using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yrk.PdfStudio.Core.Pdf;

namespace Yrk.PdfStudio.App.Services;

internal static class PdfSnapshot
{
    // Reject exceptionally large selections rather than silently reducing the requested DPI.
    private const long MaxPixels = 32_000_000;

    internal sealed class AreaTooLargeException : Exception;

    internal static async Task<BitmapSource> RenderAsync(IPdfDocument document, int pageIndex, NormalizedRect bounds,
        int dpi, IReadOnlyList<NormalizedRect> redactions)
    {
        var size = document.PageSizes[pageIndex];
        var width = PagePixels(size.Width, dpi);
        var height = PagePixels(size.Height, dpi);
        var region = PixelBounds(bounds, width, height);
        if ((long)region.Width * region.Height > MaxPixels)
            throw new AreaTooLargeException();

        var bitmap = await document.RenderPageRegionAsync(pageIndex, width, height, region).ConfigureAwait(false);
        foreach (var mark in redactions)
        {
            // Intersect after rounding outwards so even a partially covered crop edge pixel is masked.
            var mask = PixelBounds(mark, width, height);
            var x1 = Math.Max(0, mask.X - region.X);
            var y1 = Math.Max(0, mask.Y - region.Y);
            var x2 = Math.Min(bitmap.Width, mask.X + mask.Width - region.X);
            var y2 = Math.Min(bitmap.Height, mask.Y + mask.Height - region.Y);
            if (x2 <= x1 || y2 <= y1) continue;

            for (var y = y1; y < y2; y++)
                Array.Clear(bitmap.Pixels, y * bitmap.Stride + x1 * 4, (x2 - x1) * 4);
        }

        // PDFium's bitmap is opaque BGRx. Ignore the unused fourth byte in every pixel.
        var image = BitmapSource.Create(bitmap.Width, bitmap.Height, dpi, dpi, PixelFormats.Bgr32, null,
            bitmap.Pixels, bitmap.Stride);
        image.Freeze();
        return image;
    }

    private static int PagePixels(double points, int dpi) =>
        Math.Max(1, checked((int)Math.Round(points * dpi / 72)));

    private static PdfPixelRegion PixelBounds(NormalizedRect bounds, int width, int height)
    {
        var left = (int)Math.Floor(Math.Clamp(bounds.X, 0, 1) * width);
        var top = (int)Math.Floor(Math.Clamp(bounds.Y, 0, 1) * height);
        var right = (int)Math.Ceiling(Math.Clamp(bounds.X + bounds.Width, 0, 1) * width);
        var bottom = (int)Math.Ceiling(Math.Clamp(bounds.Y + bounds.Height, 0, 1) * height);
        return new(left, top, right - left, bottom - top);
    }

    internal static string DefaultFileName(string source, int pageIndex) =>
        Loc.F("{0} page {1}.png", Path.GetFileNameWithoutExtension(source), pageIndex + 1);

    internal static void Copy(BitmapSource image) => Clipboard.SetDataObject(CreateClipboardData(image), copy: true);

    internal static DataObject CreateClipboardData(BitmapSource image)
    {
        using var dib = Encode(new BmpBitmapEncoder(), image);
        // A DIB has the BMP info header and pixels, with the 14-byte file header removed.
        const int fileHeaderSize = 14;
        var data = new DataObject();
        data.SetData("PNG", Encode(new PngBitmapEncoder(), image), autoConvert: false);
        data.SetData(DataFormats.Dib, new MemoryStream(dib.GetBuffer(), fileHeaderSize,
            (int)dib.Length - fileHeaderSize, writable: false), autoConvert: false);
        data.SetData(DataFormats.Bitmap, image, autoConvert: false);
        return data;
    }

    private static MemoryStream Encode(BitmapEncoder encoder, BitmapSource image)
    {
        var stream = new MemoryStream();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(stream);
        stream.Position = 0;
        return stream;
    }

    internal static void SavePng(BitmapSource image, string path, bool overwrite)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".yrk-snapshot-{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                encoder.Save(stream);
            }
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
