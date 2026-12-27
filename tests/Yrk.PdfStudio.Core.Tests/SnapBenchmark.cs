using System.Diagnostics;
using System.Text;
using Yrk.PdfStudio.Core.Pdf.Measure;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
namespace Yrk.PdfStudio.Core.Tests;

public class SnapBenchmark(Xunit.Abstractions.ITestOutputHelper output)
{
    // Run this filter alone in Release with YRK_SNAP_BENCH=1. One warm-up, then five measured rounds.
    [Fact]
    public async Task Drawing()
    {
        if (Environment.GetEnvironmentVariable("YRK_SNAP_BENCH") != "1") return;
        var content = new StringBuilder();
        var probes = new List<(int X, int Y)>();
        for (int i = 0; i < 49968; i++)
        {
            int x = 40 + i % 224 * 40, y = 40 + i / 224 * 40;
            content.Append(System.Globalization.CultureInfo.InvariantCulture, $"{x - 14} {y} m {x + 10} {y} l {x} {y - 14} m {x} {y + 10} l\n");
            if (i % 500 == 0) probes.Add((x, y));
        }
        for (int i = -16; i < 16; i++)
        {
            content.Append(System.Globalization.CultureInfo.InvariantCulture, $"9100 {9200 + i} m 9240 {9200 + i} l {9200 + i} 9100 m {9200 + i} 9240 l\n");
            probes.Add((9200 + i, 9200 + i));
        }
        content.Append("S\n");
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "grid.pdf");
            WritePdf(path, content.ToString());
            using var engine = new PdfiumEngine();
            await using var doc = await engine.OpenAsync(path);
            var times = new List<double>();
            var memory = new List<long>();
            var queries = new List<double>();
            for (int round = -1; round < 5; round++)
            {
                await Measure(round);
            }

            async Task Measure(int round)
            {
                GC.GetTotalMemory(true);
                var before = GC.GetTotalAllocatedBytes(true);
                var timer = Stopwatch.StartNew();
                var points = await doc.GetSnapPointsAsync(0);
                var index = new PdfSnapIndex(points, 10000, 10000);
                timer.Stop();
                var bytes = GC.GetTotalAllocatedBytes(true) - before;
                output.WriteLine($"heap {GC.GetTotalMemory(true)}");
                int correct = 0;
                foreach (var (x, y) in probes)
                {
                    var start = Stopwatch.GetTimestamp();
                    var hit = index.Nearest((x + .1) / 10000, 1 - (y + .1) / 10000, 7.5);
                    var elapsed = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                    if (round >= 0) queries.Add(elapsed);
                    if (hit is { } p && p.Kind == PdfSnapKind.Intersection && Math.Abs(p.X * 10000 - x) < .001 && Math.Abs((1 - p.Y) * 10000 - y) < .001) correct++;
                }
                GC.KeepAlive(index);
                Assert.Equal(probes.Count, correct);
                if (round >= 0)
                {
                    times.Add(timer.Elapsed.TotalMilliseconds);
                    memory.Add(bytes);
                    output.WriteLine($"{times.Last()} {bytes} hits {correct}/{probes.Count}");
                }
            }

            output.WriteLine($"median {times.Order().ElementAt(2)} ms {memory.Order().ElementAt(2)} B query us median {queries.Order().ElementAt(queries.Count / 2)} p95 {queries.Order().ElementAt((int)Math.Ceiling(.95 * queries.Count) - 1)}");
        }

        finally
        {
            folder.Delete(true);
        }
    }

    internal static void WritePdf(string path, string content, int rotation = 0, string resources = "", string extra = "")
    {
        string[] objects = ["<< /Type /Catalog /Pages 2 0 R >>","<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /Rotate {rotation} /MediaBox [0 0 10000 10000] /Resources << {resources} >> /Contents 4 0 R >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream", ..extra.Split('|',StringSplitOptions.RemoveEmptyEntries)];
        var pdf = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        foreach (var obj in objects)
        {
            offsets.Add(pdf.Length);
            pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"{offsets.Count} 0 obj\n{obj}\nendobj\n");
        }
        int offset = pdf.Length;
        pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var pos in offsets) pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"{pos:D10} 00000 n \n");
        pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"trailer\n<< /Root 1 0 R /Size {objects.Length + 1} >>\nstartxref\n{offset}\n%%EOF\n");
        File.WriteAllText(path, pdf.ToString(), Encoding.ASCII);
    }
}
