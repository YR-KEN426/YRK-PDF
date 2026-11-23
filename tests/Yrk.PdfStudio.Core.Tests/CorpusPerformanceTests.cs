using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Xunit.Abstractions;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Pdfium;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("Corpus")]
public sealed class CorpusPerformanceTests(ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions ReportJsonOptions = new() { WriteIndented = true };

    private sealed class PerformanceFactAttribute : FactAttribute
    {
        public PerformanceFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("YRK_PERF") != "1") Skip = "Set YRK_PERF=1 to record corpus timings.";
        }
    }

    private sealed record Measurement(string Name, int Pages, long FileBytes, double OpenMs, double RenderMs, double SearchMs, double SaveMs);

    [PerformanceFact]
    public async Task Records_warm_medians_for_every_corpus_sample()
    {
        using var engine = new PdfiumEngine();
        var folder = Directory.CreateTempSubdirectory("yrk-corpus-perf-");
        try
        {
            var measuredAt = DateTimeOffset.UtcNow;
            var results = new List<Measurement>();
            output.WriteLine("Sample | Pages | Bytes | Open ms | Render ms | Search ms | Save ms");
            foreach (var name in CorpusPdfFactory.Names)
            {
                var sample = await CorpusPdfFactory.CreateAsync(name, folder.FullName, engine);
                var timings = new List<double[]>();
                for (var round = 0; round < 4; round++)
                {
                    var watch = Stopwatch.StartNew();
                    await using var document = await engine.OpenAsync(sample.Path, sample.Password);
                    var open = watch.Elapsed.TotalMilliseconds;
                    Assert.Equal(sample.Pages, document.PageCount);
                    watch.Restart();
                    var size = document.PageSizes[0];
                    var bitmap = await document.RenderPageAsync(0, 800, (int)Math.Round(800 * size.Height / size.Width));
                    var render = watch.Elapsed.TotalMilliseconds;
                    Assert.Equal(800, bitmap.Width);
                    watch.Restart();
                    var matches = 0;
                    for (var page = 0; page < document.PageCount; page++)
                        matches += (await document.FindTextAsync(page, sample.Query, PdfSearchOptions.None)).Count;
                    var search = watch.Elapsed.TotalMilliseconds;
                    Assert.Equal(name != "scan", matches > 0);
                    var target = Path.Combine(folder.FullName, $"{name}-perf-{round}.pdf");
                    watch.Restart();
                    await document.SaveAsync(target);
                    var save = watch.Elapsed.TotalMilliseconds;
                    // Reopen outside the timed interval to catch unusable benchmark output.
                    await using (var check = await engine.OpenAsync(target, sample.Password)) Assert.Equal(sample.Pages, check.PageCount);
                    File.Delete(target);
                    if (round > 0) timings.Add([open, render, search, save]); // Round zero is warm-up, per file.
                }
                double Median(int column) => timings.Select(t => t[column]).Order().ElementAt(1);
                var result = new Measurement(name, sample.Pages, new FileInfo(sample.Path).Length, Median(0), Median(1), Median(2), Median(3));
                results.Add(result);
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{name} | {result.Pages} | {result.FileBytes} | {result.OpenMs:F2} | {result.RenderMs:F2} | {result.SearchMs:F2} | {result.SaveMs:F2}"));
            }
            var directory = Path.Combine(FindRepository(), "tests", "Corpus", "perf-results");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "perf-" + measuredAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json");
            var report = new
            {
                MeasuredAtUtc = measuredAt,
                Machine = "anonymous-local",
                DotNetVersion = RuntimeInformation.FrameworkDescription,
                Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                Configuration = "Current test build; warm file cache; one warm-up plus median of three fresh opens",
                RenderWidthPixels = 800,
                SearchScope = "All pages; sequential; same query for warm-up and measured rounds",
                Results = results,
            };
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, ReportJsonOptions));
            output.WriteLine("Saved tests/Corpus/perf-results/" + Path.GetFileName(path));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static string FindRepository()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "plan.md")) && Directory.Exists(Path.Combine(directory.FullName, "tests", "Yrk.PdfStudio.Core.Tests")))
                return directory.FullName;
        throw new DirectoryNotFoundException("Run corpus benchmarks with OutDir inside the repository.");
    }
}

