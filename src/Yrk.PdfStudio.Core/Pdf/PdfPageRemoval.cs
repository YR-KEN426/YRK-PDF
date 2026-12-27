using Yrk.PdfStudio.Core.Pdf.Cos;

using Yrk.PdfStudio.Core.Pdf.Redaction;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.PdfStudio.Core.Pdf;

/// <summary>Removes the remaining references to deleted pages before a whole-file rewrite.</summary>
public static class PdfPageRemoval
{
    /// <param name="removeSignatures">
    /// Takes the signature values out first, for a copy that loses its signatures anyway. Otherwise a signed file is refused.
    /// </param>
    public static byte[] Finish(byte[] pdf, string? password = null, bool pagesRemoved = true,
        IReadOnlyDictionary<string, string>? replacedFormValues = null, bool removeSignatures = false,
        bool allowUnverifiedResources = false, bool stripIllustrator = true)
    {
        try
        {
            var document = Open(pdf, password);
            if (removeSignatures) RemoveSignatureValues(document);
            if (HasSignatures(document))
                throw new PdfException("A signed PDF cannot be rewritten after removing pages.");
            if (document.GetPages().Count == 0)
                throw new PdfException("The PDF has no remaining pages.");

            // Before the clean-up below, which cuts links that lead to private data.
            var privateData = stripIllustrator ? TakeIllustratorData(document) : null;
            if (pagesRemoved) Detach(document, pagesRemoved: true);
            else DropUsageRights(document);
            RemovePurgedComments(document);
            if (replacedFormValues is { Count: > 0 }) RemoveObsoleteFormValues(document, replacedFormValues);
            PdfRedactor.PrunePageResources(document, allowUnverifiedResources);
            if (privateData is not null) CheckNotShared(document, privateData);
            var output = CosCompactWriter.Write(document, document.Crypt);
            if (stripIllustrator) CheckNoIllustratorData(Open(output, password));
            return output;
        }
        catch (Exception ex) when (ex is not PdfException)
        {
            throw new PdfException("The deleted pages could not be removed.", ex);
        }
    }

    // A purged annotation can still be reachable from a reply, popup or another extension
    // dictionary. PDFium keeps the deletion marker on that object even after removing it from /Annots.
    private static void RemovePurgedComments(CosDocument document)
    {
        var deleted = document.ObjectIds.Select(document.GetObject).OfType<CosDictionary>()
            .Where(annotation => document.Resolve(annotation["YRK_Deleted"]) is CosString marker
                && int.TryParse(marker.ToText(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out _))
            .ToHashSet();
        if (deleted.Count == 0) return;

        foreach (var annotation in deleted.ToArray())
            if (document.Resolve(annotation["Popup"]) is CosDictionary popup) deleted.Add(popup);
        foreach (var id in document.ObjectIds)
            if (document.GetObject(id) is CosDictionary annotation
                && document.Resolve(annotation["Subtype"]) is CosName { Value: "Popup" }
                && document.Resolve(annotation["Parent"]) is CosDictionary parent && deleted.Contains(parent))
                deleted.Add(annotation);

        bool IsDeleted(CosObject value) => document.Resolve(value) is CosDictionary annotation && deleted.Contains(annotation);
        foreach (var page in document.GetPages())
            if (document.Resolve(page.Dictionary["Annots"]) is CosArray annots) annots.Items.RemoveAll(IsDeleted);

        var pending = new Stack<CosObject>();
        var seen = new HashSet<CosObject>();
        pending.Push(document.Trailer);
        while (pending.TryPop(out var value))
        {
            if (document.Resolve(value) is not { } node || !seen.Add(node)) continue;
            switch (node)
            {
                case CosDictionary dictionary:
                    foreach (var key in dictionary.Entries.Keys.ToArray())
                    {
                        var child = dictionary[key]!;
                        if (IsDeleted(child)) dictionary[key] = null;
                        else pending.Push(child);
                    }
                    break;
                case CosArray array:
                    for (var i = 0; i < array.Count; i++)
                        if (IsDeleted(array[i])) array.Items[i] = CosNull.Instance;
                        else pending.Push(array[i]);
                    break;
                case CosStream stream:
                    pending.Push(stream.Dictionary);
                    break;
            }
        }
        foreach (var annotation in deleted) annotation.Entries.Clear();
    }

    // PDFium commits /V but leaves the default and rich-text value in the field.
    // Restrict cleanup to fields whose existing value the user replaced.
    private static void RemoveObsoleteFormValues(CosDocument document, IReadOnlyDictionary<string, string> replaced)
    {
        if (document.Resolve(document.Catalog["AcroForm"]) is not CosDictionary form) return;
        var seen = new HashSet<CosObject>();
        Visit(form["Fields"], "", null, 0);

        bool ContainsValue(CosObject? value, string expected) => document.Resolve(value) switch
        {
            CosArray array => array.Items.Any(item => Matches(item, expected)),
            _ => Matches(value, expected),
        };

        bool Matches(CosObject? value, string expected) => document.Resolve(value) switch
        {
            CosString text => text.ToText() == expected,
            CosName state => state.Value == expected,
            _ => false,
        };

        void Visit(CosObject? value, string prefix, string? replacedValue, int depth)
        {
            if (depth > 500) throw new PdfException("The PDF contains a deeply nested form.");
            if (document.Resolve(value) is not { } node || !seen.Add(node)) return;
            if (node is CosArray array)
            {
                foreach (var child in array.Items) Visit(child, prefix, replacedValue, depth + 1);
            }
            else if (node is CosDictionary field)
            {
                var own = (document.Resolve(field["T"]) as CosString)?.ToText();
                var name = own is null ? prefix : prefix.Length == 0 ? own : prefix + "." + own;
                if (own is not null)
                {
                    replacedValue = replaced.TryGetValue(name, out var old) && !ContainsValue(field["V"], old) ? old : null;
                }
                if (replacedValue is not null)
                {
                    if (ContainsValue(field["DV"], replacedValue)) field["DV"] = null;
                    field["RV"] = null;
                    // A single choice can be restored from /V without stale selection indices.
                    if (document.Resolve(field["V"]) is not CosArray) field["I"] = null;
                }
                Visit(field["Kids"], name, replacedValue, depth + 1);
            }
        }
    }

    /// <summary>
    /// Takes the /Illustrator entries out, including those in form XObjects and behind indirect references, and
    /// returns what they held: the artwork streams at any depth and the entries' own values. Null when there are none.
    /// </summary>
    private static HashSet<CosObject>? TakeIllustratorData(CosDocument document)
    {
        var roots = new List<CosObject>();
        // The whole graph is listed first, so nothing is missed while entries are removed.
        foreach (var dictionary in Written(document).OfType<CosDictionary>())
        {
            if (dictionary["PieceInfo"] is not { } entry) continue;
            if (Follow(document, entry) is not { } value) continue;
            if (value is not CosDictionary info) throw new PdfException("The PDF piece information could not be checked.");
            if (!info.Entries.Remove("Illustrator", out var app)) continue;
            roots.Add(app);
            if (info.Entries.Count == 0) dictionary["PieceInfo"] = null;
        }
        if (roots.Count == 0) return null;

        // Links back to the document's pages are not private data.
        var pages = PageTree(document);
        var data = new HashSet<CosObject>(Reachable(document, roots, pages).OfType<CosStream>(), ReferenceEqualityComparer.Instance);
        // A link to a deleted page leads to fonts and images that the remaining pages or fields may also use.
        // Only what is reached through such a page, and also belongs to them, is not private.
        data.ExceptWith(PageContent(document, pages).Except(Reachable(document, roots, pages, skipPageContent: true), ReferenceEqualityComparer.Instance).OfType<CosObject>());
        foreach (var root in roots)
        {
            if (Follow(document, root) is not { } app || pages.Contains(app)) continue;
            data.Add(app);
            if (app is CosDictionary dictionary && Follow(document, dictionary["Private"]) is { } own && !pages.Contains(own)) data.Add(own);
        }
        return data;
    }

    private static void CheckNotShared(CosDocument document, HashSet<CosObject> privateData)
    {
        if (privateData.Overlaps(Written(document)))
            throw new PdfException("Illustrator private data is still referenced elsewhere.");
    }

    private static void CheckNoIllustratorData(CosDocument document)
    {
        if (TakeIllustratorData(document) is not null) throw new PdfException("Illustrator data survived the rewrite.");
    }

    /// <summary>The catalog and the pages with their parents, found from the top: a /Parent entry alone proves nothing.</summary>
    private static HashSet<CosObject> PageTree(CosDocument document)
    {
        var tree = new HashSet<CosObject>(ReferenceEqualityComparer.Instance) { document.Catalog };
        var pending = new Stack<CosObject?>([document.Catalog["Pages"]]);
        while (pending.TryPop(out var item))
        {
            if (Follow(document, item) is not CosDictionary node || !tree.Add(node)) continue;
            if ((document.Resolve(node["Type"]) as CosName)?.Value != "Page" && Follow(document, node["Kids"]) is CosArray kids)
                foreach (var kid in kids.Items) pending.Push(kid);
        }
        return tree;
    }

    /// <summary>What is used to draw the pages in the page tree and the form: not attachments, actions or other data of annotations.</summary>
    private static HashSet<CosObject> PageContent(CosDocument document, HashSet<CosObject> pages)
    {
        var roots = new List<CosObject>();
        foreach (var node in pages.OfType<CosDictionary>())
        {
            Add(node, "Resources");
            Add(node, "Contents");
            Add(Follow(document, node["AcroForm"]), "DR");
            if (Follow(document, node["Annots"]) is CosArray annotations)
                foreach (var annotation in annotations.Items) Add(Follow(document, annotation), "AP");
        }

        void Add(CosObject? owner, string key)
        {
            if ((owner as CosDictionary)?[key] is { } part) roots.Add(part);
        }
        return Reachable(document, roots, pages);
    }

    /// <summary>The object at the end of any number of references; null for a missing or null object and for a loop.</summary>
    private static CosObject? Follow(CosDocument document, CosObject? value)
    {
        var seen = new HashSet<CosObjectId>();
        while (value is CosReference reference) value = seen.Add(reference.Id) ? document.GetObject(reference.Id) : null;
        return value is CosNull ? null : value;
    }

    /// <summary>Everything a rewrite keeps (<see cref="CosCompactWriter"/> starts from the same entries).</summary>
    private static HashSet<CosObject> Written(CosDocument document) =>
        Reachable(document, new[] { document.Trailer["Root"], document.Trailer["Info"], document.Crypt?.Dictionary }.OfType<CosObject>(), []);

    /// <summary>Every object under <paramref name="roots"/>, not entering <paramref name="stop"/>. References are followed one by one, like the writer does.</summary>
    /// <param name="skipPageContent">Does not enter the page parts of a dictionary that calls itself a page.</param>
    private static HashSet<CosObject> Reachable(CosDocument document, IEnumerable<CosObject> roots, HashSet<CosObject> stop, bool skipPageContent = false)
    {
        var nodes = new HashSet<CosObject>(ReferenceEqualityComparer.Instance);
        var ids = new HashSet<CosObjectId>();
        var pending = new Stack<CosObject>(roots);
        while (pending.TryPop(out var item))
        {
            if (item is CosReference reference)
            {
                if (ids.Add(reference.Id) && document.GetObject(reference.Id) is { } target) pending.Push(target);
                continue;
            }
            if (item is CosNull || stop.Contains(item) || !nodes.Add(item)) continue;
            if (item is CosStream stream) pending.Push(stream.Dictionary);
            else if (item is CosArray array)
                foreach (var child in array.Items) pending.Push(child);
            else if (item is CosDictionary dictionary)
            {
                var page = skipPageContent && (document.Resolve(dictionary["Type"]) as CosName)?.Value == "Page";
                foreach (var (key, child) in dictionary.Entries)
                    if (!page || key is not ("Parent" or "Resources" or "Contents" or "Annots" or "Thumb" or "Metadata" or "B")) pending.Push(child);
            }
        }
        return nodes;
    }

    // Reopening an incremental save loses the undo history. Only a signature covering
    // the current revision establishes a baseline for a signature-removing copy.
    public static bool HasUncertainSignedEdits(byte[] pdf, string? password)
    {
        var document = Open(pdf, password);
        if (!HasSignatures(document)) return false;
        foreach (var id in document.ObjectIds)
        {
            if (document.GetObject(id) is not CosDictionary field || !IsSignedField(document, field)
                || document.Resolve(field["V"]) is not CosDictionary signature) continue;
            if (document.Resolve(signature["ByteRange"]) is CosArray { Count: 4 } range
                && document.Resolve(range[2]) is CosInteger offset && document.Resolve(range[3]) is CosInteger length
                && offset.Value > 0 && length.Value > 0 && offset.Value == pdf.Length - length.Value)
                return false;
        }
        return true;
    }

    public static byte[] StripIllustrator(byte[] pdf)
    {
        var document = Open(pdf, null);
        if (TakeIllustratorData(document) is not { } privateData) return pdf;
        CheckNotShared(document, privateData);
        var output = CosCompactWriter.Write(document, document.Crypt);
        CheckNoIllustratorData(Open(output, null));
        return output;
    }

    public static bool HasSignatures(byte[] pdf, string? password = null)
    {
        try
        {
            return HasSignatures(Open(pdf, password));
        }
        catch (Exception ex) when (ex is not PdfException)
        {
            throw new PdfException("The PDF signatures could not be checked.", ex);
        }
    }

    public static (bool HasXfa, bool HasUsageRights) GetFormFeatures(byte[] pdf, string? password = null)
    {
        var document = Open(pdf, password);
        var form = document.Resolve(document.Catalog["AcroForm"]) as CosDictionary;
        var permissions = document.Resolve(document.Catalog["Perms"]) as CosDictionary;
        return (form is not null && document.Resolve(form["XFA"]) is CosArray or CosStream,
            permissions is not null && (document.Resolve(permissions["UR"]) is CosDictionary
                || document.Resolve(permissions["UR3"]) is CosDictionary));
    }

    public static int CountRevisions(byte[] pdf)
    {
        try
        {
            var document = CosDocument.Load(pdf);
            if (document.WasReconstructed)
                throw new PdfException("The PDF revision chain could not be read.");
            return document.RevisionCount;
        }
        catch (Exception ex) when (ex is not PdfException)
        {
            throw new PdfException("The PDF revisions could not be counted.", ex);
        }
    }

    private static CosDocument Open(byte[] pdf, string? password)
    {
        var document = CosDocument.Load(pdf, password ?? string.Empty);
        if (document.IsLocked)
            throw new PdfPasswordRequiredException(passwordWasWrong: password is not null);
        return document;
    }

    private static bool HasSignatures(CosDocument document)
    {
        if (document.Resolve(document.Catalog["Perms"]) is CosDictionary permissions
            && document.Resolve(permissions["DocMDP"]) is CosDictionary)
            return true;

        var pending = new Stack<(CosObject? Node, bool Signature)>();
        if (document.Resolve(document.Catalog["AcroForm"]) is CosDictionary form)
            pending.Push((form["Fields"], false));

        var seen = new HashSet<(CosObject, bool)>();
        while (pending.TryPop(out var entry))
        {
            if (document.Resolve(entry.Node) is not { } node || !seen.Add((node, entry.Signature)))
                continue;
            if (node is CosArray array)
            {
                foreach (var child in array.Items) pending.Push((child, entry.Signature));
            }
            else if (node is CosDictionary field)
            {
                var signature = document.Resolve(field["FT"]) is CosName type
                    ? type.Value == "Sig" : entry.Signature;
                if (signature && document.Resolve(field["V"]) is CosDictionary) return true;
                pending.Push((field["Kids"], signature));
            }
        }
        // An incremental deletion can leave a populated signature field outside /Fields.
        // It still signed bytes in the input, even if its widget is no longer displayed.
        return document.ObjectIds.Any(id => document.GetObject(id) is CosDictionary field && IsSignedField(document, field));
    }

    private static bool IsSignedField(CosDocument document, CosDictionary field)
    {
        if (document.Resolve(field["V"]) is not CosDictionary) return false;
        var parents = new HashSet<CosDictionary>();
        for (var node = field; node is not null && parents.Add(node); node = document.Resolve(node["Parent"]) as CosDictionary)
            if (document.Resolve(node["FT"]) is CosName type) return type.Value == "Sig"; // A field can inherit its type.
        return false;
    }

    private static void RemoveSignatureValues(CosDocument document)
    {
        PdfSignatureValues.Remove(document);
        // Fields no longer listed in /Fields, for example on a deleted page.
        foreach (var id in document.ObjectIds)
            if (document.GetObject(id) is CosDictionary field && IsSignedField(document, field))
                field["V"] = null;
    }

    internal static void Detach(CosDocument document, bool pagesRemoved) => new Detacher(document, pagesRemoved).Run();

    private static List<CosDictionary> DropUsageRights(CosDocument document)
    {
        var removed = new List<CosDictionary>();
        if (document.Resolve(document.Catalog["Perms"]) is not CosDictionary permissions) return removed;
        foreach (var key in new[] { "UR", "UR3" })
        {
            if (document.Resolve(permissions[key]) is CosDictionary signature) removed.Add(signature);
            permissions[key] = null;
        }
        if (permissions.Entries.Count == 0) document.Catalog["Perms"] = null;
        return removed;
    }

    private sealed class Detacher
    {
        private readonly CosDocument _document;
        private readonly bool _pagesRemoved;
        private readonly IReadOnlyList<CosPage> _pages;
        private readonly HashSet<CosDictionary> _livePages;
        private readonly HashSet<CosDictionary> _liveAnnotations = [];
        private readonly HashSet<CosDictionary> _discarded = [];
        private readonly Dictionary<CosDictionary, bool> _checkedActions = [];
        private readonly Dictionary<string, CosObject> _destinations = new(StringComparer.Ordinal);

        public Detacher(CosDocument document, bool pagesRemoved)
        {
            _document = document;
            _pagesRemoved = pagesRemoved;
            _pages = document.GetPages();
            _livePages = _pages.Select(p => p.Dictionary).ToHashSet();
            foreach (var page in _pages)
                if (Array(page.Dictionary["Annots"]) is { } annotations)
                    foreach (var item in annotations.Items)
                        if (Dict(item) is { } annotation) _liveAnnotations.Add(annotation);
        }

        private CosDictionary? Dict(CosObject? value) => _document.Resolve(value) as CosDictionary;
        private CosArray? Array(CosObject? value) => _document.Resolve(value) as CosArray;
        private string? Name(CosObject? value) => (_document.Resolve(value) as CosName)?.Value;
        private bool Missing(CosObject? value) => _document.Resolve(value) is null or CosNull;
        private bool GonePage(CosObject? value) => value is not null && (Missing(value)
            || Dict(value) is { } page && !_livePages.Contains(page) && Name(page["Type"]) == "Page");

        private bool Removed(CosObject? value) => Dict(value) is { } d && _discarded.Contains(d);

        private CosReference Reference(CosObject? value, CosDictionary dictionary) =>
            value as CosReference ?? _document.AddObject(dictionary);

        private bool IsAnnotation(CosDictionary dictionary) => Name(dictionary["Type"]) == "Annot"
            || dictionary["Type"] is null && (dictionary["Rect"] is not null || Name(dictionary["Subtype"]) == "Widget")
            && Name(dictionary["Subtype"]) is "Widget" or "Link" or "Text" or "Popup" or "FreeText"
                or "Line" or "Square" or "Circle" or "Polygon" or "PolyLine" or "Highlight" or "Underline"
                or "Squiggly" or "StrikeOut" or "Stamp" or "Caret" or "Ink" or "FileAttachment" or "Sound"
                or "Movie" or "Screen" or "PrinterMark" or "TrapNet" or "Watermark" or "3D" or "Redact" or "RichMedia";

        private bool GoneAnnotation(CosDictionary annotation) => !_liveAnnotations.Contains(annotation)
            && (_discarded.Contains(annotation) || GonePage(annotation["P"])
                || _pagesRemoved && Missing(annotation["P"]) && IsAnnotation(annotation)
                    && !(Name(annotation["Subtype"]) == "Popup" && Dict(annotation["Parent"]) is { } parent
                        && _liveAnnotations.Contains(parent)));

        public void Run()
        {
            var catalog = _document.Catalog;
            // Look at detached page dictionaries before clearing them. Annotations may lack /P.
            foreach (var id in _document.ObjectIds)
            {
                if (_document.GetObject(id) is not CosDictionary page
                    || Name(page["Type"]) != "Page" || _livePages.Contains(page)) continue;
                _discarded.Add(page);
                if (Array(page["Annots"]) is { } annotations)
                    foreach (var item in annotations.Items)
                        if (Dict(item) is { } annotation && !_liveAnnotations.Contains(annotation))
                            if (Dict(annotation["P"]) is not { } owner || !_livePages.Contains(owner))
                                _discarded.Add(annotation);
            }

            var named = Dict(catalog["Dests"]);
            var names = Dict(catalog["Names"]);
            var tree = names?["Dests"];
            if (named is not null)
                foreach (var (key, value) in named.Entries)
                    _destinations["/" + key] = value;
            foreach (var (key, value) in TreeEntries(tree, "Names"))
                if (_document.Resolve(key) is CosString text)
                    _destinations["(" + text.ToText()] = value;

            foreach (var annotation in _liveAnnotations)
            {
                CleanTarget(annotation);
                foreach (var key in new[] { "Popup", "Parent", "IRT" })
                    if (Dict(annotation[key]) is { } other && (GoneAnnotation(other)
                        || _pagesRemoved && key == "IRT" && !_liveAnnotations.Contains(other) && Missing(other["P"])))
                    {
                        _discarded.Add(other);
                        annotation[key] = null;
                    }
                if (GonePage(annotation["P"])) annotation["P"] = null;
            }

            foreach (var page in _pages) CleanActions(page.Dictionary);
            CleanActions(catalog);
            if (catalog["OpenAction"] is { } open)
            {
                if (Array(open) is not null || _document.Resolve(open) is CosName or CosString)
                {
                    if (GoneDestination(open)) catalog["OpenAction"] = null;
                }
                else if (BadAction(open, [], 0)) catalog["OpenAction"] = null;
            }

            if (Dict(catalog["Outlines"]) is { } outlines)
            {
                var outlineReference = Reference(catalog["Outlines"], outlines);
                catalog["Outlines"] = outlineReference;
                var seen = new HashSet<CosDictionary> { outlines };
                var kept = OutlineChildren(outlines, seen, 0);
                LinkOutlines(outlines, outlineReference, kept, false);
            }

            if (named is not null)
                foreach (var key in named.Entries.Keys.ToArray())
                    if (GoneDestination(named[key])) named[key] = null;
            if (names is not null && tree is not null && !PruneTree(tree, "Names", (_, value) => !GoneDestination(value)))
                names["Dests"] = null;

            CleanFields(catalog);
            CleanThreads(catalog);
            CleanStructure(catalog);

            _discarded.UnionWith(DropUsageRights(_document));
            SafetyNet();
        }

        private bool GoneDestination(CosObject? value)
        {
            var seen = new HashSet<CosObject>();
            while (value is not null)
            {
                var target = _document.Resolve(value);
                if (target is null or CosNull) return true;
                if (!seen.Add(target)) return false;
                switch (target)
                {
                    case CosArray { Count: > 0 } array:
                        return GonePage(array[0]) || Missing(array[0]);
                    case CosDictionary dictionary:
                        value = dictionary["D"];
                        break;
                    case CosName name:
                        if (!_destinations.TryGetValue("/" + name.Value, out value)) return false;
                        break;
                    case CosString text:
                        if (!_destinations.TryGetValue("(" + text.ToText(), out value)) return false;
                        break;
                    default:
                        return false;
                }
            }
            // A GoTo without a destination provides no evidence of a deleted page.
            return false;
        }

        private void CleanTarget(CosDictionary owner)
        {
            if (owner["Dest"] is { } destination && GoneDestination(destination)) owner["Dest"] = null;
            CleanActions(owner);
        }

        private void CleanActions(CosDictionary owner)
        {
            if (owner["A"] is { } action && BadAction(action, [], 0)) owner["A"] = null;
            if (Dict(owner["AA"]) is { } additional)
            {
                foreach (var key in additional.Entries.Keys.ToArray())
                    if (BadAction(additional[key], [], 0)) additional[key] = null;
                if (additional.Entries.Count == 0) owner["AA"] = null;
            }
        }

        private bool BadAction(CosObject? value, HashSet<CosDictionary> active, int depth)
        {
            CheckDepth(depth);
            if (Dict(value) is not { } action) return true;
            if (_checkedActions.TryGetValue(action, out var bad)) return bad;
            if (!active.Add(action)) return true;
            try
            {
                if (Name(action["S"]) == "GoTo" && GoneDestination(action["D"]))
                {
                    _discarded.Add(action);
                    _checkedActions[action] = true;
                    return true;
                }
                if (Array(action["Next"]) is { } chain)
                {
                    chain.Items.RemoveAll(item => BadAction(item, active, depth + 1));
                    if (chain.Count == 0) action["Next"] = null;
                }
                else if (action["Next"] is { } next && BadAction(next, active, depth + 1))
                    action["Next"] = null;
                _checkedActions[action] = false;
                return false;
            }
            finally
            {
                active.Remove(action);
            }
        }

        private sealed record Outline(CosObject Reference, CosDictionary Item, List<Outline> Children, bool Closed);

        private List<Outline> OutlineChildren(CosDictionary parent, HashSet<CosDictionary> seen, int depth)
        {
            CheckDepth(depth);
            var kept = new List<Outline>();
            for (var reference = parent["First"]; reference is not null && Dict(reference) is { } item && seen.Add(item);)
            {
                var next = item["Next"];
                var children = OutlineChildren(item, seen, depth + 1);
                var gone = item["Dest"] is { } dest && GoneDestination(dest)
                    || Dict(item["A"]) is { } action && Name(action["S"]) == "GoTo" && GoneDestination(action["D"]);
                if (gone)
                {
                    _discarded.Add(item);
                    kept.AddRange(children);
                }
                else
                {
                    CleanTarget(item);
                    kept.Add(new Outline(Reference(reference, item), item, children, (_document.Resolve(item["Count"]) as CosInteger)?.Value < 0));
                }
                reference = next;
            }
            return kept;
        }

        private static int LinkOutlines(CosDictionary parent, CosObject parentReference, List<Outline> children, bool closed)
        {
            var visible = 0;
            parent["First"] = children.Count == 0 ? null : children[0].Reference;
            parent["Last"] = children.Count == 0 ? null : children[^1].Reference;
            for (var i = 0; i < children.Count; i++)
            {
                var child = children[i];
                child.Item["Parent"] = parentReference;
                child.Item["Prev"] = i == 0 ? null : children[i - 1].Reference;
                child.Item["Next"] = i + 1 == children.Count ? null : children[i + 1].Reference;
                var descendants = LinkOutlines(child.Item, child.Reference, child.Children, child.Closed);
                visible += 1 + (child.Closed ? 0 : descendants);
            }
            parent["Count"] = children.Count == 0 ? null : new CosInteger(closed ? -visible : visible);
            return visible;
        }

        private IEnumerable<(CosObject Key, CosObject Value)> TreeEntries(CosObject? root, string pairsKey)
        {
            var pending = new Stack<CosObject?>();
            var seen = new HashSet<CosDictionary>();
            pending.Push(root);
            while (pending.TryPop(out var item))
            {
                if (Dict(item) is not { } node || !seen.Add(node)) continue;
                if (Array(node[pairsKey]) is { } pairs)
                    for (var i = 0; i + 1 < pairs.Count; i += 2)
                        yield return (pairs[i], pairs[i + 1]);
                if (Array(node["Kids"]) is { } kids)
                    foreach (var kid in kids.Items) pending.Push(kid);
            }
        }

        // Preserve the tree layout and refresh the bounds of every surviving node.
        private bool PruneTree(CosObject root, string pairsKey, Func<CosObject, CosObject, bool> keep)
        {
            var seen = new HashSet<CosDictionary>();
            return Visit(root, 0) is not null;

            (CosObject First, CosObject Last)? Visit(CosObject item, int depth)
            {
                CheckDepth(depth);
                if (Dict(item) is not { } node || !seen.Add(node)) return null;
                (CosObject First, CosObject Last)? bounds = null;
                if (Array(node[pairsKey]) is { } pairs)
                {
                    var retained = new List<CosObject>();
                    for (var i = 0; i + 1 < pairs.Count; i += 2)
                    {
                        if (!keep(pairs[i], pairs[i + 1])) continue;
                        retained.Add(pairs[i]);
                        retained.Add(pairs[i + 1]);
                    }
                    node[pairsKey] = new CosArray(retained);
                    if (retained.Count > 0) bounds = (retained[0], retained[^2]);
                }
                if (Array(node["Kids"]) is { } kids)
                {
                    var retained = new List<CosObject>();
                    foreach (var kid in kids.Items)
                    {
                        if (Visit(kid, depth + 1) is not { } child) continue;
                        retained.Add(kid);
                        bounds = (bounds?.First ?? child.First, child.Last);
                    }
                    node["Kids"] = retained.Count == 0 ? null : new CosArray(retained);
                }
                node["Limits"] = bounds is { } limits && (depth > 0 || node["Limits"] is not null)
                    ? new CosArray([limits.First, limits.Last]) : null;
                return bounds;
            }
        }

        private void CleanFields(CosDictionary catalog)
        {
            if (Dict(catalog["AcroForm"]) is not { } form || Array(form["Fields"]) is not { } fields) return;
            var seen = new HashSet<CosDictionary>();
            FilterFields(fields, null, 0);
            if (Array(form["CO"]) is { } calculation)
                calculation.Items.RemoveAll(item => Missing(item) || Removed(item));

            foreach (var annotation in _liveAnnotations)
                if (Removed(annotation["Parent"])) annotation["Parent"] = null;

            void FilterFields(CosArray nodes, CosReference? parent, int depth)
            {
                var kept = new List<CosObject>();
                foreach (var item in nodes.Items.ToArray())
                    if (KeepField(item, parent, depth) is { } reference) kept.Add(reference);
                nodes.Items.Clear();
                nodes.Items.AddRange(kept);
            }

            CosReference? KeepField(CosObject reference, CosReference? parent, int depth)
            {
                CheckDepth(depth);
                if (Dict(reference) is not { } field || !seen.Add(field)) return null;
                var fieldReference = Reference(reference, field);
                var isWidget = Name(field["Subtype"]) == "Widget";
                var gone = isWidget ? GoneAnnotation(field) : GonePage(field["P"]);
                if (Array(field["Kids"]) is { } kids)
                {
                    var hadKids = kids.Count > 0;
                    FilterFields(kids, fieldReference, depth + 1);
                    if (kids.Count > 0) gone = false;
                    else if (hadKids) gone = true;
                }
                if (gone)
                {
                    _discarded.Add(field);
                    return null;
                }
                field["Parent"] = parent;
                CleanActions(field);
                return fieldReference;
            }
        }

        private void CleanThreads(CosDictionary catalog)
        {
            if (Array(catalog["Threads"]) is not { } threads)
            {
                foreach (var page in _pages) page.Dictionary["B"] = null;
                return;
            }
            var keptThreads = new List<CosObject>();
            var keptBeads = new HashSet<CosDictionary>();
            foreach (var item in threads.Items)
            {
                if (Dict(item) is not { } thread) continue;
                var threadRef = Reference(item, thread);
                var beads = new List<(CosObject Reference, CosDictionary Bead)>();
                var seen = new HashSet<CosDictionary>();
                for (var beadRef = thread["F"]; beadRef is not null && Dict(beadRef) is { } bead && seen.Add(bead); beadRef = bead["N"])
                {
                    if (GonePage(bead["P"]) || Missing(bead["P"])) _discarded.Add(bead);
                    else beads.Add((Reference(beadRef, bead), bead));
                }
                if (beads.Count == 0)
                {
                    _discarded.Add(thread);
                    continue;
                }
                thread["F"] = beads[0].Reference;
                for (var i = 0; i < beads.Count; i++)
                {
                    var bead = beads[i].Bead;
                    keptBeads.Add(bead);
                    bead["T"] = threadRef;
                    bead["N"] = beads[(i + 1) % beads.Count].Reference;
                    bead["V"] = beads[(i + beads.Count - 1) % beads.Count].Reference;
                }
                keptThreads.Add(threadRef);
            }
            threads.Items.Clear();
            threads.Items.AddRange(keptThreads);
            foreach (var page in _pages)
                if (Array(page.Dictionary["B"]) is { } beads)
                    beads.Items.RemoveAll(item => Dict(item) is not { } bead || !keptBeads.Contains(bead));
        }

        private void CleanStructure(CosDictionary catalog)
        {
            if (Dict(catalog["StructTreeRoot"]) is not { } root) return;
            var seen = new HashSet<CosObject> { root };
            var retainedElements = new HashSet<CosDictionary>();
            root["K"] = KeepContent(root["K"], false, 0);

            if (root["ParentTree"] is { } parentTree
                && !PruneTree(parentTree, "Nums", (key, value) =>
                    _document.Resolve(key) is CosInteger && KeepParentEntry(value)))
                root["ParentTree"] = null;
            if (root["IDTree"] is { } idTree
                && !PruneTree(idTree, "Names", (_, value) => Dict(value) is { } element && retainedElements.Contains(element)))
                root["IDTree"] = null;

            bool KeepParentEntry(CosObject value)
            {
                if (Array(value) is not { } parents)
                    return Dict(value) is { } parent && retainedElements.Contains(parent);
                var any = false;
                for (var i = 0; i < parents.Count; i++)
                {
                    if (Dict(parents[i]) is { } element && retainedElements.Contains(element)) any = true;
                    else parents.Items[i] = CosNull.Instance;
                }
                return any;
            }

            CosObject? KeepContent(CosObject? value, bool inheritedGone, int depth)
            {
                CheckDepth(depth);
                switch (_document.Resolve(value))
                {
                    case CosArray array when seen.Add(array):
                        var children = array.Items.Select(item => KeepContent(item, inheritedGone, depth + 1))
                            .OfType<CosObject>().ToList();
                        return children.Count == 0 ? null : new CosArray(children);
                    case CosInteger:
                        return inheritedGone ? null : value;
                    case CosDictionary element when seen.Add(element):
                        var gone = element["Pg"] is { } page ? GonePage(page) : inheritedGone;
                        var type = Name(element["Type"]);
                        var hadContent = element["K"] is not null;
                        if (type == "OBJR" && ((_pagesRemoved || element["Obj"] is not null) && Missing(element["Obj"]) || Removed(element["Obj"])
                            || Dict(element["Obj"]) is { } obj && GoneAnnotation(obj))) gone = true;
                        if (hadContent)
                        {
                            element["K"] = KeepContent(element["K"], gone, depth + 1);
                            if (element["K"] is not null)
                            {
                                if (gone) element["Pg"] = null;
                                retainedElements.Add(element);
                                return value;
                            }
                            gone = true;
                        }
                        if (gone)
                        {
                            _discarded.Add(element);
                            return null;
                        }
                        retainedElements.Add(element);
                        return value;
                    default:
                        return null;
                }
            }
        }

        private void SafetyNet()
        {
            // Inspect every reachable edge, including uncommon extension dictionaries. Clear
            // detached dictionaries too, so alternative references cannot retain their data.
            var pending = new Stack<CosObject>();
            var seen = new HashSet<CosObject>();
            pending.Push(_document.Trailer);
            while (pending.TryPop(out var item))
            {
                var resolved = _document.Resolve(item);
                if (resolved is null || !seen.Add(resolved)) continue;
                switch (resolved)
                {
                    case CosStream stream:
                        pending.Push(stream.Dictionary);
                        break;
                    case CosDictionary dictionary:
                        foreach (var key in dictionary.Entries.Keys.ToArray())
                        {
                            var value = dictionary[key]!;
                            if (ShouldRemove(value)) dictionary[key] = null;
                            else pending.Push(value);
                        }
                        break;
                    case CosArray array:
                        for (var i = 0; i < array.Count; i++)
                        {
                            if (ShouldRemove(array[i])) array.Items[i] = CosNull.Instance;
                            else pending.Push(array[i]);
                        }
                        break;
                }
            }
            foreach (var dictionary in _discarded) dictionary.Entries.Clear();

            bool ShouldRemove(CosObject value)
            {
                if (value is CosReference && Missing(value)) return true;
                if (Dict(value) is not { } dictionary) return false;
                if (_discarded.Contains(dictionary)) return true;
                if (Name(dictionary["Type"]) == "Page" && !_livePages.Contains(dictionary)
                    || IsAnnotation(dictionary) && GoneAnnotation(dictionary))
                {
                    _discarded.Add(dictionary);
                    return true;
                }
                return false;
            }
        }

        private static void CheckDepth(int depth)
        {
            if (depth > 500) throw new PdfException("The PDF contains a deeply nested tree.");
        }
    }
}
