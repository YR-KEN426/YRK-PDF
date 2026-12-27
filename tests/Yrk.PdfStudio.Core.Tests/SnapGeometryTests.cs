using Yrk.PdfStudio.Core.Pdf.Measure;
using Yrk.PdfStudio.Core.Pdf.Pdfium;


namespace Yrk.PdfStudio.Core.Tests;

public sealed class SnapGeometryTests
{
    private static void Hit(PdfSnapPoint? result, PdfSnapKind kind, double x, double y)
    {
        Assert.NotNull(result);
        Assert.Equal(kind, result.Value.Kind);
        Assert.Equal(x, result.Value.X, 8);
        Assert.Equal(y, result.Value.Y, 8);
    }

    [Fact]
    public void Grid_and_priority_are_independent_of_order()
    {
        double[] coords = [.2, .4, .7];
        var grid = coords.SelectMany(c => new PdfSnapLine[] { new(-1, c, 1.5, c), new(c, -1, c, 1.5) }).ToArray();
        foreach (var lines in new[] { grid, grid.Reverse().ToArray() })
        {
            var index = new PdfSnapIndex([], 1000, 500, lines);
            foreach (double x in coords)
                foreach (double y in coords)
                {
                    Hit(index.Nearest(x + .002, y - .002, 7.5, null, out var work), PdfSnapKind.Intersection, x, y);
                    Assert.InRange(work.Cells, 1, 15);
                    Assert.InRange(work.Visits, 2, 20);
                    Assert.Equal(1, work.Pairs);
                }

            PdfSnapPoint middle = new(.403, .4, PdfSnapKind.Middle);
            PdfSnapPoint end = new(.410, .4, PdfSnapKind.End);
            Hit(new PdfSnapIndex([middle, end], 1000, 500, lines).Nearest(.403, .4, 7.5), PdfSnapKind.End, .410, .4);
            Hit(new PdfSnapIndex([middle], 1000, 500, lines).Nearest(.403, .4, 7.5), PdfSnapKind.Intersection, .4, .4);
            Hit(new PdfSnapIndex([middle], 1000, 500, lines).Nearest(.41, .4, 7.5, (.2, .4)), PdfSnapKind.Middle, .403, .4);
        }
    }

    [Fact]
    public void Only_finite_segments_intersect()
    {
        PdfSnapLine diagonal = new(0, 0, 1, 1);
        PdfSnapPoint? Query(PdfSnapLine other) =>
            new PdfSnapIndex([], 1000, 1000, [diagonal, other]).Nearest(.5, .5, 10);
        Hit(Query(new(0, 1, 1, 0)), PdfSnapKind.Intersection, .5, .5);
        Hit(Query(new(.5, .5, .8, .2)), PdfSnapKind.Intersection, .5, .5);
        Assert.Null(Query(new(.501, .499, .8, .2)));
        Assert.Null(Query(new(.3, .3, .6, .6)));
        Assert.Null(Query(new(0, .001, 1, 1.001)));
        Assert.Null(Query(new(0, 1e-15, 1, 1 - 1e-15)));
        Assert.Null(Query(new(.5, .5, .5, .5)));
        Assert.Null(Query(new(double.NaN, 0, 1, 0)));
        Assert.Null(Query(new(0, double.PositiveInfinity, 1, 0)));
        Assert.Null(Query(new(-1, 1.001, 2, 1.001)));
        var far = new PdfSnapIndex([], 1000, 1000, [new(-1e8, .5, 1e8, .5), new(.5, -1e8, .5, 1e8)]);
        Hit(far.Nearest(.5, .5, 2), PdfSnapKind.Intersection, .5, .5);
        Assert.Null(far.Nearest(double.NaN, .5, 5));
        Assert.Null(far.Nearest(.5, .5, double.PositiveInfinity));
        Assert.Null(new PdfSnapIndex([], 100, 100, [new(-1, -.01, 2, -.01), new(.5, -1, .5, 1)]).Nearest(.5, 0, 5));
    }

    [Fact]
    public void Direction_uses_display_units_and_requires_a_nearby_segment_and_origin()
    {
        var index = new PdfSnapIndex([], 1000, 500, [new(.2, .1, .2, .9)]);
        Hit(index.Nearest(.202, .5, 7.5, (.2, .3)), PdfSnapKind.Parallel, .2, .5);
        Hit(index.Nearest(.202, .5, 7.5, (.1, .496)), PdfSnapKind.Perpendicular, .202, .496);
        Assert.Null(index.Nearest(.202, .5, 7.5, (.1, .48)));
        Assert.Null(index.Nearest(.21, .5, 7.5, (.1, .5)));
        Assert.Null(index.Nearest(.202, .5, 7.5));
        var slope = new PdfSnapIndex([], 1000, 500, [new(0, 0, .5, 1)]);
        Hit(slope.Nearest(.251, .498, 7.5, (.1, .2)), PdfSnapKind.Parallel, .25, .5);
        Hit(slope.Nearest(.251, .498, 7.5, (.1, .8)), PdfSnapKind.Perpendicular, .251, .498);
    }

    [Fact]
    public void Local_overflow_never_returns_a_partial_winner()
    {
        PdfSnapLine[] lines = [new(.5, 0, .5, 1), .. Enumerable.Repeat(new PdfSnapLine(0, .5, 1, .5), 256)];
        foreach (var order in new[] { lines, lines.Reverse().ToArray() })
        {
            var index = new PdfSnapIndex([], 1000, 1000, order);
            Assert.Null(index.Nearest(.5, .5, 5, (.1, .5), out var work));
            Assert.Equal(0, work.Pairs);
            Assert.InRange(work.Visits, 1, 65536);
        }
        var full = new PdfSnapIndex([], 1000, 1000, lines[..256]);
        Hit(full.Nearest(.5, .5, 5, null, out var stats), PdfSnapKind.Intersection, .5, .5);
        Assert.Equal(32640, stats.Pairs);
        Assert.Equal(4, stats.Cells);
    }

    [Theory]
    [InlineData(400001, .49)]
    [InlineData(180000, 1)]
    public void Page_caps_disable_all_line_features_in_either_order(int count, double length)
    {
        var lines = Enumerable.Repeat(new PdfSnapLine(0, .5, length, .5), count).ToArray();
        lines[0] = new(.2, 0, .2, 1);
        for (int i = 0; i < 2; i++)
        {
            var index = new PdfSnapIndex([new(.8, .7, PdfSnapKind.End)], 1000, 1000, lines);
            Assert.False(index.HasLines);
            Assert.Null(index.Nearest(.2, .5, 5, (.1, .5)));
            Hit(index.Nearest(.8, .7, 5), PdfSnapKind.End, .8, .7);
            Array.Reverse(lines);
        }
    }

    [Theory]
    [InlineData(0, .3, .6)]
    [InlineData(90, .4, .3)]
    [InlineData(180, .7, .4)]
    [InlineData(270, .6, .7)]
    public async Task Nested_forms_closed_edge_and_off_page_ends(int rotation, double x, double y)
    {
        static string Form(string stream, string resources, string transform) =>
            $"<< /Type /XObject /Subtype /Form /BBox [-20000 -20000 20000 20000] /Matrix [1 0 0 1 {transform}] /Resources << {resources} >> /Length {stream.Length} >>\nstream\n{stream}\nendstream";
        var outer = Form("/Inner Do", "/XObject << /Inner 6 0 R >>", "1000 0");
        var inner = Form("2000 0 m 6000 0 l 6000 8000 l h S -2000 4000 m 11000 4000 l S 0 0 m 1000 0 1000 5000 1500 5000 c S", "", "-2000 0");
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "nested.pdf");
            SnapBenchmark.WritePdf(path, "/Outer Do", rotation, "/XObject << /Outer 5 0 R >>", outer + "|" + inner);
            using var engine = new PdfiumEngine();
            await using var doc = await engine.OpenAsync(path);
            var points = await doc.GetSnapPointsAsync(0);
            Assert.Equal(4, Assert.IsType<PdfSnapData>(points).Lines!.Count);
            var index = new PdfSnapIndex(points, 10000, 10000);
            Hit(index.Nearest(x, y, 5), PdfSnapKind.Intersection, x, y);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void Duplicate_cell_references_and_excessive_visits_are_bounded()
    {
        var longLines = new PdfSnapLine[] { new(-100, -100, 100, 100), new(0, 1, 1, 0) };
        var index = new PdfSnapIndex([], 1000, 1000, longLines);
        Hit(index.Nearest(.5, .5, 1000, null, out var work), PdfSnapKind.Intersection, .5, .5);
        Assert.Equal(128 * 128, work.Cells);
        Assert.Equal(1, work.Pairs);
        Assert.InRange(work.Visits, 256, 512);

        var crowded = Enumerable.Repeat(new PdfSnapLine(.5, .5, .501, .501), 65537).ToArray();
        var dense = new PdfSnapIndex([new(.5, .5, PdfSnapKind.Middle)], 1000, 1000, crowded);
        Hit(dense.Nearest(.5, .5, 1, (.2, .2), out work), PdfSnapKind.Middle, .5, .5);
        Assert.InRange(work.Visits, 0, 65536);
        Assert.Equal(0, work.Pairs);
    }

    [Fact]
    public async Task Reading_past_line_cap_keeps_later_points_and_disables_the_whole_page()
    {
        await using var app = new AppTestHarness();
        var path = app.PathFor("overflow.pdf");
        var repeated = string.Concat(Enumerable.Repeat("100 100 m 300 100 l\n", 399999));
        const string crossing = "1000 4000 m 9000 4000 l 3000 1000 m 3000 9000 l S\n";
        foreach (var content in new[] { repeated + "S\n" + crossing, crossing + repeated + "S\n" })
        {
            SnapBenchmark.WritePdf(path, content);
            await using var doc = await app.Engine.OpenAsync(path);
            var points = await doc.GetSnapPointsAsync(0);
            Assert.Null(Assert.IsType<PdfSnapData>(points).Lines);
            var index = new PdfSnapIndex(points, 10000, 10000);
            Assert.Contains(points, p => Math.Abs(p.X - .5) < .001);
            Assert.Null(index.Nearest(.3, .6, 5, (.1, .6)));
            Hit(index.Nearest(.5, .6, 5), PdfSnapKind.Middle, .5, .6);
            Hit(index.Nearest(.1, .6, 5), PdfSnapKind.End, .1, .6);
        }
    }
}
