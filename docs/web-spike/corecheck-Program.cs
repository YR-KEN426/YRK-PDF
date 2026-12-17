using Yrk.PdfStudio.Core.Pdf.Pdfium;
Console.OutputEncoding = System.Text.Encoding.UTF8;
var expected = File.ReadAllLines(args[0]);
var engine = new PdfiumEngine();
foreach (var file in args.Skip(1))
{
    await using var doc = await engine.OpenAsync(file);
    var text = (await doc.GetPageTextAsync(0)).Replace("\r", "");
    var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Skip(1).ToList();
    var ok = 0;
    for (var i = 0; i < expected.Length; i++)
    {
        var got = i < lines.Count ? lines[i].Normalize() : "<missing>";
        if (got == expected[i]) ok++; else Console.WriteLine($"  {Path.GetFileName(file)} line {i + 1}: {got}");
    }
    Console.WriteLine($"{Path.GetFileName(file)}: {ok}/{expected.Length} lines match");
}
