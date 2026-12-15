using Yrk.PdfStudio.Core.Pdf.Cos;

namespace Yrk.PdfStudio.Core.Pdf.Redaction;

/// <summary>Removes alternate marked-content text left in the redacted document.</summary>
internal sealed class MarkedContentCleaner(CosDocument document)
{
    private const int MaxDepth = 64;
    private readonly HashSet<CosDictionary> _visitedResources = new(ReferenceEqualityComparer.Instance);
    // COS streams and dictionaries have reference identity. The same stream without its own
    // resources can be called with different /Properties or /XObject dictionaries.
    private readonly HashSet<(CosStream, CosDictionary?)> _visitedStreams = [];
    private readonly Dictionary<CosStream, Content?> _streams = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(CosStream, CosDictionary?), bool> _text = [];
    private readonly Dictionary<CosDictionary, NamedProperty> _properties = new(ReferenceEqualityComparer.Instance);
    private readonly List<Content> _contents = [];
    private readonly HashSet<CosStream> _inspected = new(ReferenceEqualityComparer.Instance);

    public static void Clean(CosDocument document)
    {
        var cleaner = new MarkedContentCleaner(document);
        foreach (var page in document.GetPages())
            cleaner.VisitPage(page);
        cleaner.VisitDocumentStreams();

        foreach (var (dictionary, use) in cleaner._properties)
        {
            dictionary["Alt"] = null;
            dictionary["E"] = null;
            if (use.WithoutText && !use.WithText) dictionary["ActualText"] = null;
        }
        foreach (var content in cleaner._contents)
            cleaner.Rewrite(content);
    }

    private CosDictionary? Dictionary(CosObject? value) => document.Resolve(value) as CosDictionary;

    private bool IsForm(CosObject? value) => value is CosStream stream
        && (document.Resolve(stream.Dictionary["Subtype"]) as CosName)?.Value == "Form";

    private bool IsTilingPattern(CosObject? value) => value is CosStream stream
        && document.Resolve(stream.Dictionary["PatternType"]) is CosInteger { Value: 1 };

    private void VisitDocumentStreams()
    {
        // Some streams, such as appearances in /AcroForm /Fields, have no page context. A stream already
        // inspected with its page's resources is not inspected again without them (that would keep ActualText).
        foreach (var id in document.ObjectIds)
        {
            var value = document.GetObject(id);
            if (value is CosDictionary annotation)
                VisitAppearance(annotation, null, onlyNew: true); // Appearance streams need not say /Subtype /Form.
            else if (IsForm(value) || IsTilingPattern(value)
                || value is CosStream { Dictionary: var form } && form["BBox"] is not null && form["Subtype"] is null)
                VisitStream(new CosReference(id), null, 0, onlyNew: true);
        }
    }

    private void VisitAppearance(CosDictionary? annotation, CosDictionary? resources, bool onlyNew = false)
    {
        if (Dictionary(annotation?["AP"]) is not { } appearance) return;
        foreach (var key in new[] { "N", "D", "R" })
        {
            var value = appearance[key];
            if (Dictionary(value) is { } states)
            {
                foreach (var state in states.Entries.Values)
                    VisitStream(state, resources, 0, onlyNew: onlyNew);
            }
            else
            {
                VisitStream(value, resources, 0, onlyNew: onlyNew);
            }
        }
    }

    private void VisitPage(CosPage page)
    {
        var resources = Dictionary(page.Resources);
        var contents = page.Dictionary["Contents"];
        if (document.Resolve(contents) is CosArray)
        {
            // Parse the array together so that BDC and EMC can sit in different streams.
            var content = Read(() => new CosPageEdit(document, page).ReadContent(), bytes =>
                page.Dictionary["Contents"] = document.AddObject(CosPageEdit.Stream(bytes)));
            Inspect(content, resources);
        }
        else
        {
            VisitStream(contents, resources, 0, useOwnResources: false);
        }
        VisitResources(resources, 0);
        if (document.Resolve(page.Dictionary["Annots"]) is not CosArray annotations) return;
        foreach (var annotation in annotations.Items)
            VisitAppearance(Dictionary(annotation), resources);
    }

    private void VisitResources(CosDictionary? resources, int depth)
    {
        if (depth >= MaxDepth || resources is null || !_visitedResources.Add(resources)) return;
        if (Dictionary(resources["Properties"]) is { } properties)
        {
            foreach (var value in properties.Entries.Values)
                GetProperty(value);
        }
        if (Dictionary(resources["XObject"]) is { } xobjects)
        {
            foreach (var value in xobjects.Entries.Values)
                if (IsForm(document.Resolve(value))) VisitStream(value, resources, depth + 1);
        }
        if (Dictionary(resources["Pattern"]) is { } patterns)
        {
            foreach (var value in patterns.Entries.Values)
                if (IsTilingPattern(document.Resolve(value)))
                    VisitStream(value, resources, depth + 1);
        }
        if (Dictionary(resources["Font"]) is { } fonts)
        {
            foreach (var value in fonts.Entries.Values)
                VisitFont(value, resources, depth + 1);
        }
        if (Dictionary(resources["ExtGState"]) is { } states)
        {
            foreach (var value in states.Entries.Values)
            {
                var state = Dictionary(value);
                VisitStream(Dictionary(state?["SMask"])?["G"], resources, depth + 1);
                if (document.Resolve(state?["Font"]) is CosArray { Count: > 0 } font)
                    VisitFont(font[0], resources, depth + 1);
            }
        }
    }

    private void VisitFont(CosObject? value, CosDictionary resources, int depth)
    {
        var font = Dictionary(value);
        if ((document.Resolve(font?["Subtype"]) as CosName)?.Value != "Type3"
            || Dictionary(font?["CharProcs"]) is not { } glyphs) return;
        var scope = Dictionary(font?["Resources"]) ?? resources;
        foreach (var glyph in glyphs.Entries.Values)
            VisitStream(glyph, scope, depth, useOwnResources: false);
    }

    private void VisitStream(CosObject? value, CosDictionary? fallback, int depth, bool useOwnResources = true, bool onlyNew = false)
    {
        if (depth >= MaxDepth || value is not CosReference reference || document.Resolve(reference) is not CosStream stream)
            return;
        var resources = (useOwnResources ? Dictionary(stream.Dictionary["Resources"]) : null) ?? fallback;
        if (onlyNew && _inspected.Contains(stream)) return;
        if (!_visitedStreams.Add((stream, resources))) return;
        _inspected.Add(stream);
        Inspect(ReadStream(stream, reference), resources);
        VisitResources(resources, depth);
    }

    private Content? ReadStream(CosStream stream, CosReference reference)
    {
        if (!_streams.TryGetValue(stream, out var content))
        {
            content = Read(() => CosFilters.Decode(stream, document.Resolve), bytes =>
            {
                var dictionary = stream.Dictionary.Clone();
                dictionary["DecodeParms"] = null;
                document.Replace(reference.Id, CosPageEdit.Stream(bytes, dictionary));
            });
            _streams.Add(stream, content);
        }
        return content;
    }

    private Content? Read(Func<byte[]> decode, Action<byte[]> save)
    {
        try
        {
            var data = decode();
            var operations = ContentTokenizer.Parse(data);
            var hasProperties = operations.Any(op => op.Operator is "BDC" or "DP");
            var content = new Content(hasProperties ? data : [], operations, save);
            if (hasProperties) _contents.Add(content);
            return content;
        }
        catch (Exception ex) when (ex is PdfException or IOException or InvalidDataException or FormatException
            or OverflowException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            // Keep the original stream or page array, including its encoding, when inspection fails.
            return null;
        }
    }

    private NamedProperty? GetProperty(CosObject? value)
    {
        if (Dictionary(value) is not { } dictionary
            || (document.Resolve(dictionary["Type"]) as CosName)?.Value is "OCG" or "OCMD") return null;
        if (!_properties.TryGetValue(dictionary, out var property))
            _properties.Add(dictionary, property = new NamedProperty(dictionary));
        return property;
    }

    private void Inspect(Content? content, CosDictionary? resources)
    {
        var properties = Dictionary(resources?["Properties"]);
        if (content is null)
        {
            // An unreadable consumer may use the named property around text.
            if (properties is not null)
                foreach (var value in properties.Entries.Values)
                    if (GetProperty(value) is { } property) property.WithText = true;
            return;
        }
        if (content.Data.Length == 0) return;

        var spans = new Stack<(ContentOperation Start, int TextCount)>();
        var textCount = 0;
        void EndSpan()
        {
            if (!spans.TryPop(out var span) || span.Start.Operator is not ("BDC" or "DP")
                || span.Start.Operands is not [CosName, var operand]) return;
            var property = operand is CosName name ? GetProperty(properties?[name.Value]) : null;
            var withText = span.TextCount != textCount;
            if (property is not null)
            {
                property.WithText |= withText;
                property.WithoutText |= !withText;
            }
            if (!content.Spans.TryGetValue(span.Start, out var uses))
                content.Spans.Add(span.Start, uses = []);
            uses.Add((property, withText));
        }

        foreach (var op in content.Operations)
        {
            if (op.Operator is "BMC" or "BDC") spans.Push((op, textCount));
            else if (op.Operator == "EMC") EndSpan();
            else if (op.Operator == "DP")
            {
                spans.Push((op, textCount)); // A marked point: its alternate text covers no drawing.
                EndSpan();
            }
            else if (spans.Count > 0 && (ShowsText(op) || FormShowsText(op, resources, 0) != false))
                textCount++; // All currently open spans include this drawing.
        }
        while (spans.Count > 0) EndSpan();
    }

    private static bool ShowsText(ContentOperation op) => op.Operator switch
    {
        // PDFium shows the last operand, even when there are extra ones before it.
        "Tj" or "'" or "\"" => op.Operands is [.., CosString { Bytes.Length: > 0 }],
        "TJ" => op.Operands is [.., CosArray array] && array.Items.Any(item => item is CosString { Bytes.Length: > 0 }),
        _ => false,
    };

    // Unknown forms may show text. Keep ActualText when decoding or bounded traversal can't tell.
    private bool? FormShowsText(ContentOperation op, CosDictionary? resources, int depth,
        HashSet<(CosStream, CosDictionary?)>? visited = null)
    {
        if (op.Operator != "Do") return false;
        if (resources is null) return null;
        if (op.Operands is not [CosName name]
            || Dictionary(resources["XObject"])?[name.Value] is not CosReference reference
            || document.Resolve(reference) is not CosStream stream || !IsForm(stream)) return false;

        var scope = Dictionary(stream.Dictionary["Resources"]) ?? resources;
        var key = (stream, scope);
        if (_text.TryGetValue(key, out var cached)) return cached;
        if (depth >= MaxDepth) return null;
        var isRoot = visited is null;
        visited ??= [];
        if (!visited.Add(key)) return false;

        var content = ReadStream(stream, reference);
        if (content is null) return null;
        if (content.Operations.Any(ShowsText)) return _text[key] = true;
        var uncertain = false;
        foreach (var child in content.Operations)
        {
            var result = FormShowsText(child, scope, depth + 1, visited);
            if (result == true) return _text[key] = true;
            uncertain |= result is null;
        }
        if (uncertain) return null;
        // A nested result can skip forms already explored by its caller.
        // Cache an absence of text only for the whole search.
        if (isRoot) _text[key] = false;
        return false;
    }

    private void Rewrite(Content content)
    {
        if (content.Spans.Count == 0) return;
        using var output = new MemoryStream();
        var cursor = 0;
        foreach (var (op, uses) in content.Spans.OrderBy(pair => pair.Key.Start))
        {
            var withText = uses.Any(use => use.WithText);
            var named = uses[0].Property;
            CosDictionary? properties = null;
            if (op.Operands[1] is CosDictionary inline
                && (inline["Alt"] is not null || inline["E"] is not null || (!withText && inline["ActualText"] is not null)))
            {
                properties = inline.Clone();
                properties["Alt"] = null;
                properties["E"] = null;
                if (!withText) properties["ActualText"] = null;
            }
            else if (!withText && named is { WithText: true } && named.Dictionary["ActualText"] is not null
                && uses.All(use => ReferenceEquals(use.Property, named)))
            {
                // A text span sharing this dictionary still needs its ActualText.
                var copy = named.Dictionary.Clone();
                copy["ActualText"] = null;
                properties = MakeDirect(copy, 0) as CosDictionary;
            }
            if (properties is null) continue;

            output.Write(content.Data.AsSpan(cursor, op.Start - cursor));
            var writer = new CosWriter(output);
            writer.Write(op.Operands[0]);
            writer.WriteRaw(" ");
            writer.Write(properties);
            writer.WriteRaw(" " + op.Operator);
            cursor = op.End;
        }
        if (cursor == 0) return;
        output.Write(content.Data.AsSpan(cursor));
        content.Save(output.ToArray());
    }

    // Inline operands cannot carry indirect object numbers, which change at compaction.
    private CosObject? MakeDirect(CosObject? value, int depth)
    {
        if (depth >= MaxDepth) return null;
        var resolved = document.Resolve(value);
        switch (resolved)
        {
            case CosDictionary dictionary:
                if ((document.Resolve(dictionary["Type"]) as CosName)?.Value is "OCG" or "OCMD") return null;
                var copy = new CosDictionary();
                foreach (var (key, child) in dictionary.Entries)
                {
                    if (MakeDirect(child, depth + 1) is not { } item) return null;
                    copy[key] = item;
                }
                return copy;
            case CosArray array:
                var items = new CosArray();
                foreach (var child in array.Items)
                {
                    if (MakeDirect(child, depth + 1) is not { } item) return null;
                    items.Items.Add(item);
                }
                return items;
            case CosStream:
                return null;
            default:
                return resolved;
        }
    }

    private sealed class Content(byte[] data, List<ContentOperation> operations, Action<byte[]> save)
    {
        public byte[] Data { get; } = data;
        public List<ContentOperation> Operations { get; } = operations;
        public Action<byte[]> Save { get; } = save;
        public Dictionary<ContentOperation, List<(NamedProperty? Property, bool WithText)>> Spans { get; } = [];
    }

    private sealed class NamedProperty(CosDictionary dictionary)
    {
        public CosDictionary Dictionary { get; } = dictionary;
        public bool WithText { get; set; }
        public bool WithoutText { get; set; }
    }
}
