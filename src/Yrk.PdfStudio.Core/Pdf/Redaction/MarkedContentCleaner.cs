using System.Text;
using Yrk.PdfStudio.Core.Pdf.Cos;

namespace Yrk.PdfStudio.Core.Pdf.Redaction;

/// <summary>Removes alternate marked-content text left in the redacted document.</summary>
internal sealed class MarkedContentCleaner(CosDocument document)
{
    private const int MaxDepth = 64;
    private readonly HashSet<CosDictionary> _visitedResources = new(ReferenceEqualityComparer.Instance);
    // COS streams and dictionaries have reference identity. The same stream without its own
    // resources can be called with different /Properties or /XObject dictionaries.
    private readonly HashSet<(CosStream, CosDictionary?, bool?)> _visitedStreams = [];
    private readonly List<(CosReference Reference, CosDictionary? Scope, CosStream Stream)> _deferredForms = [];
    private readonly HashSet<(CosStream, CosDictionary?)> _deferredScopes = [];
    private readonly HashSet<CosStream> _deferredStreams = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<(CosReference Reference, CosDictionary? Resources, bool? FontSet)> _formCalls = [];
    private readonly HashSet<(CosStream, CosDictionary?, bool?)> _scheduledForms = [];
    private readonly Dictionary<(CosStream, CosDictionary?), Content?> _streams = [];
    private readonly Dictionary<CosStream, Content?> _firstParse = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<CosStream, HashSet<int>> _streamPages = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<CosStream> _uncertainStreams = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<int> _uncertainPages = [];
    private int? _pageIndex;
    private readonly Dictionary<(CosStream, CosDictionary?, bool?), bool> _text = [];
    private readonly Dictionary<CosDictionary, NamedProperty> _properties = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Content> _contents = [];
    private readonly HashSet<CosStream> _inspected = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<CosStream> _sharedPageStreams = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<CosStream> _arrayPageStreams = new(ReferenceEqualityComparer.Instance);

    public static HashSet<int> FindUncertainPages(CosDocument document)
    {
        var cleaner = new MarkedContentCleaner(document);
        var pages = document.GetPages();
        cleaner.FindSharedPageStreams(pages);
        for (var index = 0; index < pages.Count; index++)
        {
            cleaner._pageIndex = index;
            // Walk each page's resource graph to associate shared streams with every owner.
            cleaner._visitedResources.Clear();
            cleaner._visitedStreams.Clear();
            cleaner.VisitPage(pages[index]);
        }
        return cleaner._uncertainPages;
    }

    public static void Clean(CosDocument document, bool removeUnusedActualText = false)
    {
        var cleaner = new MarkedContentCleaner(document);
        var pages = document.GetPages();
        cleaner.FindSharedPageStreams(pages);
        foreach (var page in pages)
            cleaner.VisitPage(page);
        cleaner.VisitFormCalls();
        cleaner.VisitDocumentStreams();
        cleaner.VisitFormCalls();
        // Resource dictionaries also contain unused forms. Inspect those with unknown initial
        // state, but do not let that speculative context override an actual invocation.
        for (var i = 0; i < cleaner._deferredForms.Count; i++)
        {
            var (reference, scope, stream) = cleaner._deferredForms[i];
            if (cleaner._visitedStreams.Contains((stream, scope, true))
                || cleaner._visitedStreams.Contains((stream, scope, false))
                || cleaner._visitedStreams.Contains((stream, scope, null))) continue;
            cleaner.VisitStream(reference, scope, 0);
            cleaner.VisitFormCalls();
        }

        foreach (var (dictionary, use) in cleaner._properties)
        {
            dictionary["Alt"] = null;
            dictionary["E"] = null;
            if (!use.WithText && (use.WithoutText || removeUnusedActualText)) dictionary["ActualText"] = null;
        }
        foreach (var content in cleaner._contents)
            cleaner.Rewrite(content);
    }

    private CosDictionary? Dictionary(CosObject? value) => document.Resolve(value) as CosDictionary;

    private bool IsForm(CosObject? value) => value is CosStream stream
        && (document.Resolve(stream.Dictionary["Subtype"]) as CosName)?.Value == "Form";

    private bool IsTilingPattern(CosObject? value) => value is CosStream stream
        && document.Resolve(stream.Dictionary["PatternType"]) is CosInteger { Value: 1 };

    private void FindSharedPageStreams(IReadOnlyList<CosPage> pages)
    {
        var seen = new HashSet<CosStream>(ReferenceEqualityComparer.Instance);
        foreach (var page in pages)
        {
            var contents = document.Resolve(page.Dictionary["Contents"]);
            if (contents is CosArray array)
            {
                foreach (var stream in array.Items.Select(document.Resolve).OfType<CosStream>())
                {
                    _arrayPageStreams.Add(stream);
                    if (!seen.Add(stream)) _sharedPageStreams.Add(stream);
                }
            }
            else if (contents is CosStream stream && !seen.Add(stream))
                _sharedPageStreams.Add(stream);
        }
    }

    private void VisitDocumentStreams()
    {
        // Some streams, such as appearances in /AcroForm /Fields, have no page context. A stream already
        // inspected with its page's resources is not inspected again without them (that would keep ActualText).
        foreach (var id in document.ObjectIds)
        {
            if (document.GetObject(id) is CosDictionary annotation)
                VisitAppearance(annotation, null, onlyNew: true); // Appearance streams need not say /Subtype /Form.
        }
        VisitFormCalls();
        // Recognize appearances before considering otherwise unreferenced form-like streams.
        foreach (var id in document.ObjectIds)
        {
            var value = document.GetObject(id);
            if (IsForm(value) || IsTilingPattern(value)
                || value is CosStream { Dictionary: var form } && form["BBox"] is not null && form["Subtype"] is null)
                VisitStream(new CosReference(id), null, 0, onlyNew: true,
                    fontSet: IsTilingPattern(value) ? false : null, deferForm: IsForm(value));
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
                    VisitStream(state, resources, 0, onlyNew: onlyNew, fontSet: false, appearance: true);
            }
            else
            {
                VisitStream(value, resources, 0, onlyNew: onlyNew, fontSet: false, appearance: true);
            }
        }
    }

    private void VisitPage(CosPage page)
    {
        var resources = Dictionary(page.Resources);
        var contents = page.Dictionary["Contents"];
        if (document.Resolve(contents) is CosArray array)
        {
            // Also compare shared array members under their actual color-space scopes.
            // Combined content below still determines the marked-content span boundaries.
            if (_pageIndex is not null)
                foreach (var item in array.Items)
                    if (item is CosReference member && document.Resolve(member) is CosStream part
                        && _sharedPageStreams.Contains(part))
                        ReadStream(part, member, resources);
            // Parse the array together so that BDC and EMC can sit in different streams.
            var content = Read(() => new CosPageEdit(document, page).ReadContent(), bytes =>
                page.Dictionary["Contents"] = document.AddObject(CosPageEdit.Stream(bytes)), resources);
            if (content is { Data.Length: > 0 }) _contents.Add(content);
            Inspect(content, resources, false);
        }
        else if (contents is CosReference reference && document.Resolve(reference) is CosStream stream
            && _sharedPageStreams.Contains(stream))
        {
            // Shared page streams can draw different things under different /XObject scopes.
            // Keep the original whole-stream inspection for other aliases, but use a page-local
            // copy on rewrite so one page's non-text span cannot erase another page's ActualText.
            // If an array uses this stream, only its combined content can determine span boundaries.
            if (!_arrayPageStreams.Contains(stream)) VisitStream(contents, resources, 0, useOwnResources: false, fontSet: false);
            if (ReadStream(stream, reference, resources) is { } original)
            {
                var local = new Content(original.Data, original.Operations, bytes =>
                    page.Dictionary["Contents"] = document.AddObject(RewrittenStream(stream, bytes)));
                if (local.Data.Length > 0) _contents.Add(local);
                Inspect(local, resources, false);
            }
            else Inspect(null, resources, false);
        }
        else
        {
            VisitStream(contents, resources, 0, useOwnResources: false, fontSet: false);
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
                if (IsForm(document.Resolve(value))) VisitStream(value, resources, depth + 1, deferForm: true);
        }
        if (Dictionary(resources["Pattern"]) is { } patterns)
        {
            foreach (var value in patterns.Entries.Values)
                if (IsTilingPattern(document.Resolve(value)))
                    VisitStream(value, resources, depth + 1, fontSet: false);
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
            VisitStream(glyph, scope, depth, useOwnResources: false, fontSet: false);
    }

    private void VisitStream(CosObject? value, CosDictionary? fallback, int depth, bool useOwnResources = true,
        bool onlyNew = false, bool? fontSet = null, bool deferForm = false, bool appearance = false)
    {
        if (depth >= MaxDepth || value is not CosReference reference || document.Resolve(reference) is not CosStream stream)
            return;
        var ownResources = useOwnResources ? Dictionary(stream.Dictionary["Resources"]) : null;
        var resources = ownResources ?? fallback;
        if (onlyNew && (_inspected.Contains(stream) || deferForm && _deferredStreams.Contains(stream))) return;
        if (deferForm && _pageIndex is null)
        {
            if (!_deferredScopes.Add((stream, resources))) return;
            _deferredStreams.Add(stream);
            _deferredForms.Add((reference, resources, stream));
        }
        else
        {
            if (!_visitedStreams.Add((stream, resources, fontSet))) return;
            _inspected.Add(stream);
            Inspect(ReadStream(stream, reference, resources, appearance), resources, fontSet);
        }
        VisitResources(resources, depth);
    }

    private void VisitFormCalls()
    {
        while (_formCalls.TryDequeue(out var call))
            VisitStream(call.Reference, call.Resources, 0, fontSet: call.FontSet);
    }

    private void ScheduleForm(CosReference reference, CosStream stream, CosDictionary? resources, bool? fontSet)
    {
        var scope = Dictionary(stream.Dictionary["Resources"]) ?? resources;
        if (_scheduledForms.Add((stream, scope, fontSet))) _formCalls.Enqueue((reference, scope, fontSet));
    }

    private Content? ReadStream(CosStream stream, CosReference reference, CosDictionary? colorSpaceResources, bool appearance = false)
    {
        var key = (stream, Dictionary(colorSpaceResources?["ColorSpace"]));
        if (_pageIndex is { } index)
        {
            if (!_streamPages.TryGetValue(stream, out var owners))
                _streamPages.Add(stream, owners = []);
            owners.Add(index);
        }
        if (!_streams.TryGetValue(key, out var content))
        {
            content = Read(() => CosFilters.Decode(stream, document.Resolve), bytes =>
            {
                document.Replace(reference.Id, RewrittenStream(stream, bytes));
            }, colorSpaceResources, stream.Dictionary["Subtype"] is null
                && (appearance || stream.Dictionary["BBox"] is not null && !IsTilingPattern(stream)));
            if (_firstParse.TryGetValue(stream, out var first))
            {
                if (!SameParse(first, content)) _uncertainStreams.Add(stream);
                else content = first; // Aggregate marked-content uses when the offsets agree.
            }
            else _firstParse.Add(stream, content);
            _streams.Add(key, content);
            if (content is { Data.Length: > 0 }) _contents.Add(content);
            if (content?.Operations.Any(op => !op.InlineImageEndCertain) == true)
                _uncertainStreams.Add(stream);
        }
        if (_uncertainStreams.Contains(stream))
        {
            if (_pageIndex is null) throw UncertainImage();
            _uncertainPages.UnionWith(_streamPages[stream]);
        }
        return content;
    }

    private static bool SameParse(Content? first, Content? other)
    {
        if (first is null || other is null) return first is null && other is null;
        return first.Operations.Select(op => (op.Operator, op.Start, op.End, op.InlineImageEndCertain))
            .SequenceEqual(other.Operations.Select(op => (op.Operator, op.Start, op.End, op.InlineImageEndCertain)));
    }

    private static PdfException UncertainImage() => new("Inline image boundaries could not be verified, so nothing was saved.");

    private static CosStream RewrittenStream(CosStream stream, byte[] bytes)
    {
        var dictionary = stream.Dictionary.Clone();
        dictionary["DecodeParms"] = null;
        return CosPageEdit.Stream(bytes, dictionary);
    }

    private Content? Read(Func<byte[]> decode, Action<byte[]> save, CosDictionary? resources, bool boundedAppearance = false)
    {
        var tooLarge = false;
        try
        {
            var data = decode();
            // Exact operator spellings are ASCII. A raw negative scan is sufficient even in
            // malformed content; matches inside strings/comments merely require the full parser.
            if (data.AsSpan().IndexOf("BDC"u8) < 0 && data.AsSpan().IndexOf("DP"u8) < 0
                && !ContentTokenizer.MayShowTextOrInvokeFormOrContainImage(data))
                return new Content([], [], save);
            if (boundedAppearance)
            {
                tooLarge = true; // Only this refusal may stop the save; a damaged stream is kept as before.
                ContentTokenizer.RequireBoundedAppearance(data);
                tooLarge = false;
            }
            var operations = ContentTokenizer.Parse(data, resources is null ? null
                : name => ContentTokenizer.ResolveNamedColorSpaceComponents(document, resources, name), stopOnUncertain: true);
            var hasProperties = operations.Any(op => op.Operator is "BDC" or "DP");
            return new Content(hasProperties ? data : [], operations, save);
        }
        catch (Exception ex) when (!tooLarge && ex is (PdfException or IOException or InvalidDataException or FormatException
            or OverflowException or ArgumentOutOfRangeException or IndexOutOfRangeException))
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

    private void Inspect(Content? content, CosDictionary? resources, bool? fontSet)
    {
        if (content?.Operations.Any(op => !op.InlineImageEndCertain) == true)
        {
            if (_pageIndex is not { } index) throw UncertainImage();
            _uncertainPages.Add(index);
        }
        if (_pageIndex is not null) return;
        var properties = Dictionary(resources?["Properties"]);
        if (content is null)
        {
            // An unreadable consumer may use the named property around text.
            if (properties is not null)
                foreach (var value in properties.Entries.Values)
                    if (GetProperty(value) is { } property) property.WithText = true;
            // The unreadable consumer may also invoke any form with an inherited font.
            if (Dictionary(resources?["XObject"]) is { } xobjects)
                foreach (var value in xobjects.Entries.Values)
                    if (value is CosReference reference && document.Resolve(reference) is CosStream stream && IsForm(stream))
                        ScheduleForm(reference, stream, resources, null);
            return;
        }
        var spans = new Stack<(RedactionContentOperation Start, int TextCount)>();
        var fonts = new Stack<bool?>();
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
            fontSet = UpdateFont(op, resources, fontSet, fonts);
            if (FindForm(op, resources) is { } form)
                ScheduleForm(form.Reference, form.Stream, resources, fontSet);
            if (op.Operator is "BMC" or "BDC") spans.Push((op, textCount));
            else if (op.Operator == "EMC") EndSpan();
            else if (op.Operator == "DP")
            {
                spans.Push((op, textCount)); // A marked point: its alternate text covers no drawing.
                EndSpan();
            }
            else if (spans.Count > 0 && (ShowsText(op, fontSet) || FormShowsText(op, resources, fontSet, 0, null, out _) != false))
                textCount++; // All currently open spans include this drawing.
        }
        while (spans.Count > 0) EndSpan();
    }

    private bool? UpdateFont(RedactionContentOperation op, CosDictionary? resources, bool? fontSet, Stack<bool?> fonts)
    {
        switch (op.Operator)
        {
            case "q": fonts.Push(fontSet); break;
            case "Q": return fonts.TryPop(out var saved) ? saved : null;
            // PDFium substitutes a default font even when a named font resource is missing.
            case "Tf": return op.Operands is [.., CosName, CosInteger or CosReal] ? true : null;
            case "gs":
                if (op.Operands is not [.., CosName name]
                    || Dictionary(Dictionary(resources?["ExtGState"])?[name.Value]) is not { } state) return null;
                if (state["Font"] is null) break;
                return document.Resolve(state["Font"]) is CosArray { Count: 2 } font
                    && Dictionary(font[0]) is not null && document.Resolve(font[1]) is CosInteger or CosReal ? true : null;
        }
        return fontSet;
    }

    private static bool ShowsText(RedactionContentOperation op, bool? fontSet) => fontSet != false && op.Operator switch
    {
        // PDFium shows the last operand, even when there are extra ones before it.
        "Tj" or "'" or "\"" => op.Operands is [.., CosString { Bytes.Length: > 0 }],
        "TJ" => op.Operands is [.., CosArray array] && array.Items.Any(item => item is CosString { Bytes.Length: > 0 }),
        _ => false,
    };

    // Unknown forms may show text. Keep ActualText when decoding or bounded traversal can't tell.
    private (CosReference Reference, CosStream Stream)? FindForm(RedactionContentOperation op, CosDictionary? resources)
    {
        if (op.Operator == "Do" && op.Operands is [.., CosName name]
            && Dictionary(resources?["XObject"])?[name.Value] is CosReference reference
            && document.Resolve(reference) is CosStream stream && IsForm(stream)) return (reference, stream);
        return null;
    }

    private bool? FormShowsText(RedactionContentOperation op, CosDictionary? resources, bool? fontSet, int depth,
        HashSet<(CosStream, CosDictionary?, bool?)>? visited, out bool skipped)
    {
        skipped = false;
        if (op.Operator != "Do") return false;
        if (resources is null) return null;
        if (FindForm(op, resources) is not { } form) return false;
        var (reference, stream) = form;

        var ownResources = Dictionary(stream.Dictionary["Resources"]);
        var scope = ownResources ?? resources;
        var key = (stream, scope, fontSet);
        if (_text.TryGetValue(key, out var cached)) return cached;
        if (depth >= MaxDepth) return null;
        var isRoot = visited is null;
        visited ??= [];
        if (!visited.Add(key))
        {
            skipped = true;
            return false;
        }
        var content = ReadStream(stream, reference, scope);
        if (content is null) return null;
        var uncertain = false;
        var fonts = new Stack<bool?>();
        foreach (var child in content.Operations)
        {
            fontSet = UpdateFont(child, scope, fontSet, fonts);
            if (ShowsText(child, fontSet)) return _text[key] = true;
            var result = FormShowsText(child, scope, fontSet, depth + 1, visited, out var childSkipped);
            if (result == true) return _text[key] = true;
            uncertain |= result is null;
            skipped |= childSkipped;
        }
        if (uncertain) return null;
        // Complete subtrees can be cached even when reached from another form. A revisit can
        // skip an ancestor's text, so cache that negative result only from the root.
        if (!skipped || isRoot) _text[key] = false;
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

    private sealed class Content(byte[] data, List<RedactionContentOperation> operations, Action<byte[]> save)
    {
        public byte[] Data { get; } = data;
        public List<RedactionContentOperation> Operations { get; } = operations;
        public Action<byte[]> Save { get; } = save;
        public Dictionary<RedactionContentOperation, List<(NamedProperty? Property, bool WithText)>> Spans { get; } = [];
    }

    private sealed class NamedProperty(CosDictionary dictionary)
    {
        public CosDictionary Dictionary { get; } = dictionary;
        public bool WithText { get; set; }
        public bool WithoutText { get; set; }
    }
}

/// <summary>An operation with the redaction tokenizer's proof of its inline-image boundary.</summary>
internal sealed record RedactionContentOperation(string Operator, IReadOnlyList<CosObject> Operands, int Start, int End,
    bool InlineImageEndCertain = true);

/// <summary>Tokenizes redaction content without interpreting inline-image samples as PDF operators.</summary>
internal static class ContentTokenizer
{
    // A decoded appearance can contain millions of tiny operators. Bound the input to the
    // allocating tokenizer after the cheap scan; a larger ambiguous appearance must fail closed.
    internal static void RequireBoundedAppearance(ReadOnlySpan<byte> data)
    {
        const int maxParseBytes = 4 * 1024 * 1024;
        if (data.Length > maxParseBytes)
            throw new PdfException("An appearance stream is too large to verify, so nothing was saved.");
    }

    // No lexical parsing or allocations. False positives (e.g. a comment) are fine.
    internal static bool MayShowTextOrInvokeFormOrContainImage(ReadOnlySpan<byte> data) =>
        data.IndexOf("BI"u8) >= 0 || data.IndexOf("Do"u8) >= 0 || data.IndexOf("Tj"u8) >= 0
        || data.IndexOf("TJ"u8) >= 0 || data.IndexOfAny((byte)'\'', (byte)'"') >= 0;

    internal static bool MayUseResources(ReadOnlySpan<byte> data) =>
        MayShowTextOrInvokeFormOrContainImage(data) || data.IndexOf("Tf"u8) >= 0 || data.IndexOf("gs"u8) >= 0
        || data.IndexOf("scn"u8) >= 0 || data.IndexOf("SCN"u8) >= 0;

    // The redaction namespace uses this tokenizer for both rewriting and resource-use proof.
    // Keep the ordinary tokenizer's operand and offset semantics, with exact inline-image extents
    // so binary samples cannot impersonate marked content, text or XObject invocations.
    public static List<RedactionContentOperation> Parse(byte[] content, Func<string, int>? namedColorSpaceComponents = null,
        bool stopOnUncertain = false)
    {
        var operations = new List<RedactionContentOperation>();
        var parser = new CosParser(content);
        var operands = new List<CosObject>();
        var start = -1;
        while (true)
        {
            parser.SkipWhitespace();
            if (parser.Position >= content.Length) break;
            if (start < 0) start = parser.Position;

            var b = content[parser.Position];
            if (!CosParser.IsWhitespace(b) && !CosParser.IsDelimiter(b)
                && b is not ((>= (byte)'0' and <= (byte)'9') or (byte)'+' or (byte)'-' or (byte)'.'))
            {
                var keywordStart = parser.Position;
                while (parser.Position < content.Length && !CosParser.IsWhitespace(content[parser.Position])
                    && !CosParser.IsDelimiter(content[parser.Position])) parser.Position++;
                var keyword = Encoding.ASCII.GetString(content, keywordStart, parser.Position - keywordStart);
                switch (keyword)
                {
                    case "true": operands.Add(new CosBoolean(true)); continue;
                    case "false": operands.Add(new CosBoolean(false)); continue;
                    case "null": operands.Add(CosNull.Instance); continue;
                    case "BI":
                        var image = ReadInlineImage(content, parser, start, namedColorSpaceComponents);
                        operations.Add(image);
                        if (stopOnUncertain && !image.InlineImageEndCertain) return operations;
                        break;
                    default: operations.Add(new RedactionContentOperation(keyword, operands.ToArray(), start, parser.Position)); break;
                }
                operands.Clear();
                start = -1;
            }
            else
            {
                try { operands.Add(parser.ParseObject()); }
                catch (PdfException) { parser.Position++; }
            }
        }
        return operations;
    }

    private static RedactionContentOperation ReadInlineImage(byte[] content, CosParser parser, int start,
        Func<string, int>? namedColorSpaceComponents)
    {
        var dictionary = new CosDictionary();
        var duplicateKey = false;
        while (true)
        {
            parser.SkipWhitespace();
            if (parser.Position >= content.Length) return new RedactionContentOperation("BI", [dictionary], start, content.Length, false);
            if (parser.PeekKeyword("ID"))
            {
                parser.Position += 2;
                break;
            }
            try
            {
                if (parser.ParseObject() is not CosName key)
                    return ScanUncertainImage(content, parser, start, dictionary);
                duplicateKey |= dictionary.Entries.ContainsKey(key.Value);
                dictionary[key.Value] = parser.ParseObject();
            }
            catch (Exception ex) when (ex is PdfException or FormatException or OverflowException
                or ArgumentOutOfRangeException or IndexOutOfRangeException)
            {
                return ScanUncertainImage(content, parser, start, dictionary);
            }
        }

        if (!duplicateKey && parser.Position < content.Length && CosParser.IsWhitespace(content[parser.Position]))
        {
            var dataStart = parser.Position + 1;
            // Accept a CRLF separator as well as the usual single whitespace after ID.
            var end = TryExactImageEnd(content, dictionary, dataStart, namedColorSpaceComponents);
            if (content[parser.Position] == '\r' && dataStart < content.Length && content[dataStart] == '\n')
            {
                var crlfEnd = TryExactImageEnd(content, dictionary, dataStart + 1, namedColorSpaceComponents);
                if (end is not null && crlfEnd is not null && end != crlfEnd)
                    return ScanUncertainImage(content, parser, start, dictionary);
                end ??= crlfEnd;
            }
            if (end is { } exact)
            {
                parser.Position = exact;
                return new RedactionContentOperation("BI", [dictionary], start, exact);
            }
        }

        return ScanUncertainImage(content, parser, start, dictionary);
    }

    private static RedactionContentOperation ScanUncertainImage(byte[] content, CosParser parser, int start, CosDictionary dictionary)
    {
        // Retain the historical offsets for diagnostics. Redaction callers stop at this uncertainty.
        for (var i = parser.Position + 1; i + 1 < content.Length; i++)
        {
            if (content[i] == 'E' && content[i + 1] == 'I' && CosParser.IsWhitespace(content[i - 1])
                && IsTokenEnd(content, i + 2))
            {
                parser.Position = i + 2;
                return new RedactionContentOperation("BI", [dictionary], start, parser.Position, false);
            }
        }
        parser.Position = content.Length;
        return new RedactionContentOperation("BI", [dictionary], start, content.Length, false);
    }

    private static int? TryExactImageEnd(byte[] content, CosDictionary image, int start,
        Func<string, int>? namedColorSpaceComponents)
    {
        try { return ExactImageEnd(content, image, start, namedColorSpaceComponents); }
        catch (Exception ex) when (ex is PdfException or IOException or InvalidDataException or FormatException
            or OverflowException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static int? ExactImageEnd(byte[] content, CosDictionary image, int start,
        Func<string, int>? namedColorSpaceComponents)
    {
        CosObject? Field(string abbreviation, string fullName) => image[abbreviation] ?? image[fullName];
        // Conflicting long and abbreviated names leave the interpretation reader-dependent.
        bool Both(string abbreviation, string fullName) => image[abbreviation] is not null && image[fullName] is not null;
        if (Both("F", "Filter") || Both("DP", "DecodeParms") || Both("W", "Width") || Both("H", "Height")
            || Both("IM", "ImageMask") || Both("CS", "ColorSpace") || Both("BPC", "BitsPerComponent")) return null;
        var filter = Field("F", "Filter");
        if (filter is not (null or CosNull or CosArray { Count: 0 }))
        {
            var first = filter is CosArray filters ? filters[0] : filter;
            if (first is not CosName name) return null;
            var parameters = Field("DP", "DecodeParms");
            if (parameters is CosArray array) parameters = array.Count > 0 ? array[0] : null;
            return InlineImageEnd.Find(content, start, name.Value, parameters) is { } encodedEnd
                ? EndOperator(content, encodedEnd) : null;
        }
        if (Field("W", "Width") is not CosInteger { Value: > 0 and <= int.MaxValue } width
            || Field("H", "Height") is not CosInteger { Value: > 0 and <= int.MaxValue } height) return null;
        var mask = Field("IM", "ImageMask");
        if (mask is not (null or CosBoolean)) return null;
        var isMask = mask is CosBoolean { Value: true };
        var bpc = Field("BPC", "BitsPerComponent");
        var bits = bpc is CosInteger integer ? integer.Value : isMask && bpc is null ? 1 : 0;
        if (bits is not (1 or 2 or 4 or 8 or 16) || isMask && bits != 1) return null;
        var components = isMask ? 1 : Components(Field("CS", "ColorSpace"), namedColorSpaceComponents);
        if (components <= 0) return null;
        // Decode (/D) changes sample values, not their size. Each row is independently byte-padded.
        var rowSamples = width.Value * components;
        var maxRowBytes = (content.Length - start) / height.Value;
        if (rowSamples > maxRowBytes * 8 / bits) return null;
        var rowBytes = (rowSamples * bits + 7) / 8;
        return EndOperator(content, start + (int)(rowBytes * height.Value));
    }

    private static int? EndOperator(byte[] content, int end)
    {
        if (end >= content.Length || !CosParser.IsWhitespace(content[end])) return null;
        while (end < content.Length && CosParser.IsWhitespace(content[end])) end++;
        return end + 1 < content.Length && content[end] == 'E' && content[end + 1] == 'I'
            && IsTokenEnd(content, end + 2) ? end + 2 : null;
    }

    private static int Components(CosObject? colorSpace, Func<string, int>? namedColorSpaceComponents) => colorSpace switch
    {
        CosName { Value: "G" or "DeviceGray" } => 1,
        CosName { Value: "RGB" or "DeviceRGB" } => 3,
        CosName { Value: "CMYK" or "DeviceCMYK" } => 4,
        CosName { Value: "I" } => 0, // Indexed requires its array parameters.
        CosName name => namedColorSpaceComponents?.Invoke(name.Value) ?? 0,
        CosArray { Count: 4 } array when array[0] is CosName { Value: "I" or "Indexed" } => 1,
        _ => 0,
    };

    internal static int ResolveNamedColorSpaceComponents(CosDocument document, CosDictionary? resources, string name)
    {
        var colorSpaces = document.Resolve(resources?["ColorSpace"]) as CosDictionary;
        return document.Resolve(colorSpaces?[name]) switch
        {
            CosName { Value: "DeviceGray" } => 1,
            CosName { Value: "DeviceRGB" } => 3,
            CosName { Value: "DeviceCMYK" } => 4,
            CosArray { Count: > 1 } array => document.Resolve(array[0]) switch
            {
                CosName { Value: "ICCBased" } when document.Resolve(array[1]) is CosStream profile
                    && document.Resolve(profile.Dictionary["N"]) is CosInteger { Value: 1 or 3 or 4 } n => (int)n.Value,
                CosName { Value: "CalGray" or "Indexed" or "Separation" } => 1,
                CosName { Value: "CalRGB" or "Lab" } => 3,
                CosName { Value: "DeviceN" } when document.Resolve(array[1]) is CosArray { Count: > 0 } names
                    && names.Items.All(item => document.Resolve(item) is CosName) => names.Count,
                _ => 0,
            },
            _ => 0,
        };
    }

    private static bool IsTokenEnd(byte[] content, int end) => end >= content.Length
        || CosParser.IsWhitespace(content[end]) || CosParser.IsDelimiter(content[end]);
}
