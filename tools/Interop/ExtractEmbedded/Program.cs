using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

const long maxFileBytes = 20 * 1024 * 1024;
const long maxTotalBytes = 100 * 1024 * 1024;
if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: ExtractEmbedded <input.pdf> <output-directory>");
    return 2;
}

static PdfItem? Resolve(PdfItem? item) => item is PdfSharp.Pdf.Advanced.PdfReference r ? r.Value : item;

try
{
    using var document = PdfReader.Open(args[0], PdfDocumentOpenMode.Import);
    var files = new List<PdfDictionary>();
    var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
    void AddFiles(PdfDictionary? dictionary)
    {
        if (dictionary is null) return;
        if (!seen.Add(dictionary)) return;
        var names = dictionary.Elements.GetDictionary("/Names");
        if (names is not null)
        {
            var array = names.Elements.GetArray("/EmbeddedFiles");
            if (array is not null)
                for (var i = 1; i < array.Elements.Count; i += 2)
                    if (Resolve(array.Elements[i]) is PdfDictionary spec && !files.Contains(spec)) files.Add(spec);
        }
        var af = dictionary.Elements.GetArray("/AF");
        if (af is not null)
            foreach (var item in af.Elements)
                if (Resolve(item) is PdfDictionary spec && !files.Contains(spec)) files.Add(spec);
    }

    AddFiles(document.Internals.Catalog.Elements.GetDictionary("/Names"));
    AddFiles(document.Internals.Catalog);
    Directory.CreateDirectory(args[1]);
    var count = 0;
    long total = 0;
    foreach (var spec in files)
    {
        var ef = spec.Elements.GetDictionary("/EF");
        var stream = ef?.Elements.GetObject("/UF") as PdfDictionary ?? ef?.Elements.GetObject("/F") as PdfDictionary;
        if (stream is null) continue;
        var bytes = stream.Stream?.UnfilteredValue ?? [];
        if (bytes.Length > maxFileBytes || total + bytes.Length > maxTotalBytes)
            throw new InvalidDataException("Embedded files exceed the extraction size limit.");
        if (!bytes.AsSpan().StartsWith("<?xml"u8) && !bytes.AsSpan().StartsWith("<"u8)) continue;
        var name = $"embedded-{++count}.xml";
        File.WriteAllBytes(Path.Combine(args[1], name), bytes);
        total += bytes.Length;
        Console.WriteLine(name);
    }
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
