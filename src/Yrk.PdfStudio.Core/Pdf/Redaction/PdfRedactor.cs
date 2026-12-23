using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.PdfStudio.Core.Pdf.Redaction;

/// <summary>An area to redact, relative to the page as displayed (0..1, origin top-left).</summary>
public sealed record PdfRedactionArea(int PageIndex, NormalizedRect Bounds);

/// <param name="ImagePages">Pages that had to be turned into images (for example scans), 0-based.</param>
public sealed record PdfRedactionResult(byte[] Output, IReadOnlyList<int> ImagePages);

/// <summary>
/// True redaction: the content under each area is removed from the file, not just covered.
/// <list type="number">
/// <item>Characters, paths, annotations and form fields inside the areas are removed and black boxes drawn.</item>
/// <item>PDFium reopens the result and reads the areas; a page where any text is left, or where an image or
/// unmeasurable text lies under an area, is replaced by an image of itself with the areas blacked out.</item>
/// <item>The file is rewritten without earlier revisions or unused objects, and checked once more.</item>
/// </list>
/// </summary>
public static class PdfRedactor
{
    private const int ImageDpi = 200;
    private const int JpegQuality = 90;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "Retain the public redaction API parameter order for existing positional callers.")]
    public static async Task<PdfRedactionResult> RedactAsync(
        byte[] pdf,
        IReadOnlyList<PdfRedactionArea> areas,
        IPdfEngine engine,
        IPdfImageCodec? codec = null,
        CancellationToken cancellationToken = default,
        string? password = null)
    {
        // A protected file is redacted without its encryption, then gets the same protection back.
        var original = pdf;
        var locked = Cos.CosDocument.Load(pdf).IsEncrypted;
        if (locked)
        {
            pdf = Security.PdfSecurity.Unlock(pdf, password, Security.PdfPermissions.Modify);
        }

        var byPage = areas
            .Where(a => a.Bounds.Width > 0 && a.Bounds.Height > 0)
            .GroupBy(a => a.PageIndex)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<NormalizedRect>)g.Select(a => a.Bounds).ToList());
        if (byPage.Count == 0)
        {
            throw new ArgumentException("There is nothing to redact.", nameof(areas));
        }

        var source = CosDocument.Load(pdf);
        // A rewrite invalidates every signature. Detach widgets before PDFium can render
        // their appearances into the replacement images on rasterized pages.
        PdfSignatureValues.RemoveFieldsAndAppearances(source);
        MaterializePageAttributes(source);
        PdfPageRemoval.Detach(source, pagesRemoved: false);
        pdf = CosCompactWriter.Write(source);
        var (removed, imagePages) = RemoveContent(pdf, byPage);
        // Inspect the original scopes before redaction can split shared streams or replace forms.
        var uncertainPages = MarkedContentCleaner.FindUncertainPages(source);
        imagePages.UnionWith(uncertainPages);
        var folder = locked ? null : Directory.CreateDirectory(Path.Combine(PdfTemporaryFiles.Shared.GetFolder("redact"), Guid.NewGuid().ToString("N")));
        try
        {
            var firstPass = folder is null ? null : Path.Combine(folder.FullName, "1.pdf");
            if (firstPass is not null) await PdfTemporaryFiles.WriteDurableAsync(firstPass, removed, cancellationToken).ConfigureAwait(false);
            var withImages = removed;
            await using (var document = await (firstPass is null ? engine.OpenBytesAsync(removed, "redaction.pdf", cancellationToken: cancellationToken)
                : engine.OpenAsync(firstPass, cancellationToken: cancellationToken)).ConfigureAwait(false))
            {
                foreach (var (page, rects) in byPage)
                {
                    if (!imagePages.Contains(page) && await HasTextAsync(document, page, rects, cancellationToken).ConfigureAwait(false))
                    {
                        imagePages.Add(page);
                    }
                }

                if (imagePages.Count > 0)
                {
                    var images = new Dictionary<int, PdfBitmap>();
                    foreach (var page in imagePages)
                    {
                        images[page] = await RenderBlackedOutAsync(document, page, byPage.GetValueOrDefault(page) ?? [], cancellationToken).ConfigureAwait(false);
                    }

                    withImages = ReplaceWithImages(removed, images, codec);
                }
            }

            var cleaned = CosDocument.Load(withImages);
            StripHiddenData(cleaned);
            PruneUnusedXObjects(source, cleaned, byPage.Keys.ToHashSet());
            // Discard detached streams before inspecting remaining alternate text.
            cleaned = CosDocument.Load(CosCompactWriter.Write(cleaned));
            // A rasterized ambiguous stream may have used a named property which is still
            // reachable through another page's resources. Remove unused replacement text too.
            MarkedContentCleaner.Clean(cleaned, removeUnusedActualText: uncertainPages.Count > 0);
            // A fresh compact file, never an incremental save: detached objects and old revisions go too.
            var output = CosCompactWriter.Write(cleaned);
            VerifyImages(source, CosDocument.Load(output), imagePages, byPage.Keys.ToHashSet());

            // Never hand back a file in which a redacted area still has text.
            var finalPass = folder is null ? null : Path.Combine(folder.FullName, "2.pdf");
            if (finalPass is not null) await PdfTemporaryFiles.WriteDurableAsync(finalPass, output, cancellationToken).ConfigureAwait(false);
            await using (var check = await (finalPass is null ? engine.OpenBytesAsync(output, "redaction.pdf", cancellationToken: cancellationToken)
                : engine.OpenAsync(finalPass, cancellationToken: cancellationToken)).ConfigureAwait(false))
            {
                foreach (var (page, rects) in byPage)
                {
                    if (await HasTextAsync(check, page, rects, cancellationToken).ConfigureAwait(false))
                    {
                        throw new PdfException($"Text on page {page + 1} could not be removed, so nothing was saved.");
                    }

                    await VerifyRenderedAreasAsync(check, page, rects, cancellationToken).ConfigureAwait(false);
                }
            }

            return new PdfRedactionResult(locked ? Security.PdfSecurity.Relock(output, original, password) : output, imagePages.Order().ToList());
        }
        finally
        {
            if (folder is not null) PdfTemporaryFiles.Shared.DeleteOwnedDirectory(folder.FullName);
        }
    }

    private static async Task<bool> HasTextAsync(IPdfDocument document, int page, IReadOnlyList<NormalizedRect> rects, CancellationToken cancellationToken)
    {
        foreach (var rect in rects)
        {
            var text = await document.GetTextInAreaAsync(page, rect, cancellationToken).ConfigureAwait(false);
            if (text.Any(c => !char.IsWhiteSpace(c) && !char.IsControl(c)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Step 1: content, annotations and fields under the areas are removed; black boxes are drawn.</summary>
    internal static (byte[] Output, HashSet<int> ImagePages) RemoveContent(
        byte[] pdf, IReadOnlyDictionary<int, IReadOnlyList<NormalizedRect>> byPage, bool blackBoxes = true, bool removeAnnotations = true, string? password = null)
    {
        var document = CosDocument.Load(pdf, password);
        if (document.IsLocked)
        {
            throw new PdfException("Password-protected PDFs cannot be redacted yet. Save an unprotected copy first.");
        }

        var pages = document.GetPages();
        var update = new CosIncrementalUpdate(document);
        var imagePages = new HashSet<int>();
        var removedAnnotations = new HashSet<CosObjectId>();
        foreach (var (index, rects) in byPage)
        {
            if (index < 0 || index >= pages.Count)
            {
                continue;
            }

            var page = pages[index];
            var userRects = rects.Select(r => ToUserSpace(page, r)).ToList();
            var edit = new CosPageEdit(document, page);
            // Text editing calls this helper with both options off; keep its established behavior.
            var redactor = new ContentRedactor(document, update, userRects, securePaths: blackBoxes || removeAnnotations);
            var result = redactor.Redact(edit.ReadContent(), edit.Resources, PdfMatrix.Identity);
            if (result.NeedsRaster)
            {
                imagePages.Add(index);
            }

            if (result.Changed)
            {
                edit.ReplaceContent(result.Content);
                foreach (var (name, value) in result.XObjectReplacements)
                {
                    edit.SetResource("XObject", name, value);
                }
            }

            foreach (var (name, value) in result.PropertyReplacements)
                edit.SetResource("Properties", name, value);
            if (blackBoxes || removeAnnotations)
                edit.SetEntry("Resources", redactor.PruneNamedProperties(result.Content, edit.Resources));
            if (removeAnnotations)
            {
                RemoveAnnotations(document, page, edit, userRects, removedAnnotations);
            }

            if (blackBoxes)
            {
                var boxes = new StringBuilder("q 0 g\n");
                foreach (var r in userRects)
                {
                    boxes.Append(CultureInfo.InvariantCulture, $"{F(r.X0)} {F(r.Y0)} {F(r.Width)} {F(r.Height)} re f\n");
                }

                edit.Append(boxes.Append("Q\n").ToString());
            }

            edit.Commit(update);
        }

        if (removedAnnotations.Count > 0)
        {
            RemoveFields(document, update, removedAnnotations);
        }

        var output = update.Build().Bytes;
        if (removedAnnotations.Count > 0)
        {
            var cleaned = CosDocument.Load(output);
            DetachRemovedAnnotations(cleaned, removedAnnotations);
            output = CosCompactWriter.Write(cleaned);
        }
        return (output, imagePages);
    }

    /// <summary>Step 2: whole pages replaced by an image of themselves.</summary>
    internal static byte[] ReplaceWithImages(byte[] pdf, IReadOnlyDictionary<int, PdfBitmap> images, IPdfImageCodec? codec)
    {
        var document = CosDocument.Load(pdf);
        var pages = document.GetPages();
        var update = new CosIncrementalUpdate(document);
        foreach (var (index, bitmap) in images)
        {
            var page = pages[index];
            var edit = new CosPageEdit(document, page);
            edit.ClearResources();
            var name = edit.AddResource("XObject", "YrkPage", update.Add(ImageStream(bitmap, codec)));

            // The bitmap is the page as displayed, so map it through the page rotation.
            var bottomLeft = page.ToUserSpace(0, 1);
            var bottomRight = page.ToUserSpace(1, 1);
            var topLeft = page.ToUserSpace(0, 0);
            edit.ReplaceContent(Encoding.ASCII.GetBytes(string.Create(
                CultureInfo.InvariantCulture,
                $"q {F(bottomRight.X - bottomLeft.X)} {F(bottomRight.Y - bottomLeft.Y)} {F(topLeft.X - bottomLeft.X)} {F(topLeft.Y - bottomLeft.Y)} {F(bottomLeft.X)} {F(bottomLeft.Y)} cm /{name} Do Q")));
            edit.Commit(update);
        }

        return update.Build().Bytes;
    }

    private static async Task<PdfBitmap> RenderBlackedOutAsync(IPdfDocument document, int page, IReadOnlyList<NormalizedRect> rects, CancellationToken cancellationToken)
    {
        var size = document.PageSizes[page];
        var scale = ImageDpi / 72.0;
        var bitmap = await document.RenderPageAsync(
            page,
            Math.Max(1, (int)Math.Round(size.Width * scale)),
            Math.Max(1, (int)Math.Round(size.Height * scale)),
            PdfWorkPriority.Background,
            cancellationToken).ConfigureAwait(false);

        foreach (var r in rects)
        {
            var x0 = Math.Clamp((int)Math.Floor(r.X * bitmap.Width), 0, bitmap.Width);
            var x1 = Math.Clamp((int)Math.Ceiling((r.X + r.Width) * bitmap.Width), 0, bitmap.Width);
            var y0 = Math.Clamp((int)Math.Floor(r.Y * bitmap.Height), 0, bitmap.Height);
            var y1 = Math.Clamp((int)Math.Ceiling((r.Y + r.Height) * bitmap.Height), 0, bitmap.Height);
            for (var y = y0; y < y1; y++)
            {
                bitmap.Pixels.AsSpan((y * bitmap.Stride) + (x0 * 4), (x1 - x0) * 4).Clear();
            }
        }

        return bitmap;
    }

    private static CosStream ImageStream(PdfBitmap bitmap, IPdfImageCodec? codec)
    {
        var dictionary = new CosDictionary()
            .Set("Type", new CosName("XObject"))
            .Set("Subtype", new CosName("Image"))
            .Set("Width", new CosInteger(bitmap.Width))
            .Set("Height", new CosInteger(bitmap.Height))
            .Set("ColorSpace", new CosName("DeviceRGB"))
            .Set("BitsPerComponent", new CosInteger(8));
        if (codec is not null)
        {
            var jpeg = codec.EncodeJpeg(new PdfRawPixels(bitmap.Width, bitmap.Height, bitmap.Stride, PdfPixelFormat.Bgrx32, bitmap.Pixels), bitmap.Width, bitmap.Height, JpegQuality);
            return new CosStream(dictionary.Set("Filter", new CosName("DCTDecode")), jpeg);
        }

        var rgb = new byte[bitmap.Width * bitmap.Height * 3];
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var s = (y * bitmap.Stride) + (x * 4);
                var t = ((y * bitmap.Width) + x) * 3;
                rgb[t] = bitmap.Pixels[s + 2];
                rgb[t + 1] = bitmap.Pixels[s + 1];
                rgb[t + 2] = bitmap.Pixels[s];
            }
        }

        return CosPageEdit.Stream(rgb, dictionary);
    }

    private static PdfRect ToUserSpace(CosPage page, NormalizedRect r) => PdfRect.Bounds(
    [
        page.ToUserSpace(r.X, r.Y), page.ToUserSpace(r.X + r.Width, r.Y),
        page.ToUserSpace(r.X, r.Y + r.Height), page.ToUserSpace(r.X + r.Width, r.Y + r.Height),
    ]);

    private static void DetachRemovedAnnotations(CosDocument document, HashSet<CosObjectId> removed)
    {
        var removedNumbers = removed.Select(id => id.Number).ToHashSet();
        bool IsRemoved(CosObject? value) => value is CosReference r && removedNumbers.Contains(r.Id.Number);
        bool IsRemovedAnnotation(CosObject? value) => IsRemoved(value)
            || document.Resolve(value) is CosDictionary d && (document.Resolve(d["Subtype"]) as CosName)?.Value == "Popup" && IsRemoved(d["Parent"]);
        // Include popups not listed in /Annots, and propagate through popup-parent chains.
        var annotations = document.ObjectIds.Select(id => (Id: id, Value: document.GetObject(id)))
            .Where(p => p.Value is CosDictionary).Select(p => (p.Id, Dictionary: (CosDictionary)p.Value!)).ToList();
        bool changed;
        do
        {
            changed = false;
            foreach (var (id, annotation) in annotations)
                if ((document.Resolve(annotation["Subtype"]) as CosName)?.Value == "Popup" && IsRemoved(annotation["Parent"]))
                {
                    changed |= removed.Add(id);
                    removedNumbers.Add(id.Number);
                }
        }
        while (changed);

        var seen = new HashSet<CosObject>(ReferenceEqualityComparer.Instance);
        void Clean(CosObject? value)
        {
            value = document.Resolve(value);
            if (value is null || !seen.Add(value)) return;
            if (value is CosArray array)
            {
                array.Items.RemoveAll(IsRemovedAnnotation);
                foreach (var child in array.Items) Clean(child);
            }
            var dictionary = value is CosStream stream ? stream.Dictionary : value as CosDictionary;
            if (dictionary is null) return;
            if ((document.Resolve(dictionary["Subtype"]) as CosName)?.Value == "Popup" && IsRemoved(dictionary["Parent"]))
            {
                dictionary.Entries.Clear();
                return;
            }
            foreach (var key in new[] { "IRT", "Parent", "Popup" })
                if (IsRemovedAnnotation(dictionary[key])) dictionary[key] = null;
            foreach (var child in dictionary.Entries.Values.ToList()) Clean(child);
        }

        Clean(document.Catalog);
        // Other links may still reach the removed objects. Erase their payload and appearance.
        foreach (var id in removed)
            if (document.GetObject(id) is CosDictionary dictionary) dictionary.Entries.Clear();
    }

    private static void RemoveAnnotations(CosDocument document, CosPage page, CosPageEdit edit, List<PdfRect> areas, HashSet<CosObjectId> removed)
    {
        if (document.Resolve(page.Dictionary["Annots"]) is not CosArray annotations)
        {
            return;
        }

        var kept = new CosArray();
        foreach (var item in annotations.Items)
        {
            if (document.Resolve(item) is CosDictionary annotation
                && document.ToRect(annotation["Rect"]) is { } r
                && areas.Any(a => a.Intersects(new PdfRect(r.X0, r.Y0, Math.Max(r.X1, r.X0 + 0.1), Math.Max(r.Y1, r.Y0 + 0.1)))))
            {
                if (item is CosReference reference)
                {
                    removed.Add(reference.Id);
                }
                else annotation.Entries.Clear();

                continue;
            }

            kept.Items.Add(item);
        }

        if (kept.Count != annotations.Count)
        {
            edit.SetEntry("Annots", kept);
        }
    }

    /// <summary>Removes deleted widgets from the form, so their values are not kept in the field tree.</summary>
    private static void RemoveFields(CosDocument document, CosIncrementalUpdate update, HashSet<CosObjectId> removed)
    {
        // Replace keeps the last write for an object number. Merge Kids, value and
        // appearance changes in one copy, while reading inheritance from the original objects.
        var replacements = new Dictionary<CosObjectId, CosDictionary>();
        CosDictionary Edit(CosObjectId id, CosDictionary field)
        {
            if (!replacements.TryGetValue(id, out var copy))
                replacements[id] = copy = field.Clone();
            return copy;
        }

        var cleared = new HashSet<CosObjectId>();
        static void ClearValues(CosDictionary field)
        {
            field["V"] = null;
            field["DV"] = null;
            field["RV"] = null;
        }

        // Clear the actual Parent chains as well as the field-tree traversal below.
        foreach (var id in removed)
        {
            var widget = document.GetObject(id) as CosDictionary;
            var parent = widget?["Parent"] as CosReference;
            while (parent is not null && cleared.Add(parent.Id) && document.Resolve(parent) is CosDictionary field)
            {
                ClearValues(Edit(parent.Id, field));
                parent = field["Parent"] as CosReference;
            }
        }

        CosArray? Filter(CosArray array, int depth)
        {
            var changed = false;
            var result = new CosArray();
            foreach (var item in array.Items)
            {
                if (item is CosReference reference && removed.Contains(reference.Id))
                {
                    changed = true;
                    continue;
                }

                if (depth < 32 && item is CosReference parentRef && document.Resolve(parentRef) is CosDictionary parent
                    && document.Resolve(parent["Kids"]) is CosArray kids && Filter(kids, depth + 1) is { } newKids)
                {
                    var copy = Edit(parentRef.Id, parent);
                    copy["Kids"] = newKids;
                    cleared.Add(parentRef.Id);
                    ClearValues(copy);
                    changed = true;
                    if (newKids.Count == 0)
                    {
                        continue; // Drop empty fields from the tree, even if references elsewhere keep them alive.
                    }
                }

                result.Items.Add(item);
            }

            return changed ? result : null;
        }

        var acroFormValue = document.Catalog["AcroForm"];
        if (document.Resolve(acroFormValue) is CosDictionary acroForm
            && document.Resolve(acroForm["Fields"]) is CosArray fields && Filter(fields, 0) is { } newFields)
        {
            if (acroFormValue is CosReference formRef)
            {
                Edit(formRef.Id, acroForm)["Fields"] = newFields;
            }
            else if (document.Trailer["Root"] is CosReference root)
            {
                Edit(root.Id, document.Catalog)["AcroForm"] = acroForm.Clone().Set("Fields", newFields);
            }
        }

        if (cleared.Count > 0)
        {
            foreach (var id in document.ObjectIds)
            {
                if (removed.Contains(id) || document.GetObject(id) is not CosDictionary widget
                    || (document.Resolve(widget["Subtype"]) as CosName)?.Value != "Widget")
                    continue;

                CosObjectId? terminalField = null;
                CosObjectId? valueOwner = null;
                string? fieldType = null;
                long? fieldFlags = null;
                var visited = new HashSet<CosObjectId>();
                var fieldId = id;
                var field = widget;
                while (visited.Count < 64 && visited.Add(fieldId))
                {
                    if (terminalField is null && document.Resolve(field["T"]) is not (null or CosNull))
                        terminalField = fieldId;
                    if (valueOwner is null && document.Resolve(field["V"]) is not (null or CosNull))
                        valueOwner = fieldId;
                    fieldType ??= (document.Resolve(field["FT"]) as CosName)?.Value;
                    fieldFlags ??= (document.Resolve(field["Ff"]) as CosInteger)?.Value;
                    if (field["Parent"] is not CosReference parent || document.Resolve(parent) is not CosDictionary ancestor)
                        break;
                    fieldId = parent.Id;
                    field = ancestor;
                }

                // No /T on the chain: a widget with its own field type or value is a field itself,
                // otherwise a kid widget belongs to its parent field.
                terminalField ??= widget["FT"] is null && widget["V"] is null && widget["Parent"] is CosReference owningField
                    ? owningField.Id : id;
                var clearValues = terminalField is { } terminal && cleared.Contains(terminal);
                if (!clearValues && (valueOwner is not { } owner || !cleared.Contains(owner))) continue;
                const int Pushbutton = 1 << 16;
                if (fieldType == "Btn" && ((fieldFlags ?? 0) & Pushbutton) != 0) continue;

                var copy = Edit(id, widget);
                if (clearValues) ClearValues(copy);
                if (fieldType == "Btn") copy["AS"] = new CosName("Off");
                else copy["AP"] = null;
            }
        }

        foreach (var (id, value) in replacements)
            update.Replace(id, value);
    }

    private static string F(double value) => CosWriter.FormatReal(value);

    private static void MaterializePageAttributes(CosDocument document)
    {
        var nodes = new HashSet<CosDictionary>(ReferenceEqualityComparer.Instance);
        foreach (var page in document.GetPages())
        {
            var chain = new List<CosDictionary> { page.Dictionary };
            var seen = new HashSet<CosDictionary>(ReferenceEqualityComparer.Instance) { page.Dictionary };
            var parent = document.Resolve(page.Dictionary["Parent"]) as CosDictionary;
            while (parent is not null && seen.Add(parent))
            {
                chain.Add(parent);
                nodes.Add(parent);
                parent = document.Resolve(parent["Parent"]) as CosDictionary;
            }

            foreach (var key in new[] { "Resources", "MediaBox", "CropBox", "Rotate" })
            {
                var inherited = chain.Select(d => d[key]).FirstOrDefault(v => key switch
                {
                    "MediaBox" or "CropBox" => document.Resolve(v) is CosArray,
                    "Rotate" => document.Resolve(v) is CosInteger,
                    _ => v is not null,
                });
                if (inherited is not null)
                {
                    page.Dictionary[key] = inherited;
                }
            }

            page.Dictionary["Resources"] ??= new CosDictionary();
            page.Dictionary["MediaBox"] ??= CosArray.FromNumbers(0, 0, 612, 792);
            page.Dictionary["CropBox"] ??= page.Dictionary["MediaBox"];
            page.Dictionary["Rotate"] = new CosInteger(page.Rotate);
        }

        // All leaves must be materialized before changing any ancestor.
        foreach (var id in document.ObjectIds)
        {
            if (document.GetObject(id) is CosDictionary dictionary && (dictionary["Type"] as CosName)?.Value == "Pages")
            {
                nodes.Add(dictionary);
            }
        }

        foreach (var node in nodes)
        {
            foreach (var key in new[] { "Resources", "MediaBox", "CropBox", "Rotate" })
            {
                node[key] = null;
            }
        }
    }

    private static void StripHiddenData(CosDocument document)
    {
        document.Trailer["Info"] = null;
        foreach (var key in new[] { "Metadata", "StructTreeRoot", "MarkInfo", "Outlines" })
        {
            document.Catalog[key] = null;
        }

        if (document.Resolve(document.Catalog["Names"]) is CosDictionary names)
        {
            names["EmbeddedFiles"] = null;
            names["JavaScript"] = null;
        }

        if (document.Resolve(document.Catalog["AcroForm"]) is CosDictionary form)
        {
            form["XFA"] = null;
        }

        bool RemoveAction(CosObject? value)
        {
            if (document.Resolve(value) is not CosDictionary action
                || (document.Resolve(action["S"]) as CosName)?.Value is not
                    ("JavaScript" or "Launch" or "ImportData" or "SubmitForm" or "GoToE" or "GoToR"
                    or "Rendition" or "Sound" or "Movie" or "RichMedia"))
            {
                return false;
            }

            action["JS"] = null;
            return true;
        }

        var visited = new HashSet<CosObject>(ReferenceEqualityComparer.Instance);
        void Clean(CosObject? value)
        {
            value = document.Resolve(value);
            if (value is null || !visited.Add(value))
            {
                return;
            }

            if (value is CosArray array)
            {
                array.Items.RemoveAll(RemoveAction);
                foreach (var item in array.Items)
                {
                    Clean(item);
                }
            }

            var dictionary = value is CosStream stream ? stream.Dictionary : value as CosDictionary;
            if (dictionary is null)
            {
                return;
            }

            var type = (document.Resolve(dictionary["Type"]) as CosName)?.Value;
            var subtype = (document.Resolve(dictionary["Subtype"]) as CosName)?.Value;
            if (type == "Filespec" || subtype == "FileAttachment")
            {
                dictionary.Entries.Clear();
                return;
            }

            foreach (var key in new[] { "AF", "Metadata", "PieceInfo", "Thumb", "AA" })
            {
                dictionary[key] = null;
            }

            if (document.Resolve(dictionary["Annots"]) is CosArray annotations)
            {
                var kept = new CosArray();
                foreach (var item in annotations.Items)
                {
                    if (document.Resolve(item) is not CosDictionary annotation)
                    {
                        continue;
                    }

                    if ((document.Resolve(annotation["Subtype"]) as CosName)?.Value == "FileAttachment")
                    {
                        continue;
                    }

                    kept.Items.Add(item);
                }

                dictionary["Annots"] = kept;
            }

            // Remove every reference to a forbidden action, including aliases and /Next chains.
            // Keep allowed action dictionaries and their other entries intact.
            foreach (var (key, child) in dictionary.Entries.ToList())
            {
                if (RemoveAction(child))
                {
                    dictionary[key] = null;
                }
                else
                {
                    Clean(child);
                }
            }
        }

        Clean(document.Catalog);
    }

    internal static CosDictionary PruneResources(CosDocument document, byte[] content, CosDictionary resources, bool requireProof = false)
    {
        var copy = resources.Clone();
        var painted = new HashSet<CosStream>(ReferenceEqualityComparer.Instance);
        var consumers = new HashSet<CosObject>(ReferenceEqualityComparer.Instance);
        try
        {
            PaintedImages(document, content, resources, null, painted, consumers);
        }
        catch (PdfException) when (!requireProof)
        {
            // Ordinary editing can keep an uncertain scope; secure redaction cannot.
            return copy;
        }

        return PruneResources(document, copy, painted, consumers);
    }

    private static CosDictionary PruneResources(CosDocument document, CosDictionary resources,
        HashSet<CosStream> painted, HashSet<CosObject> consumers, bool pruneFonts = false)
    {
        var copy = resources.Clone();
        foreach (var category in new[] { "XObject", "ExtGState", "Pattern", "Font" })
        {
            if (category == "Font" && !pruneFonts) continue;
            if (document.Resolve(resources[category]) is not CosDictionary entries) continue;
            var kept = new CosDictionary();
            foreach (var (name, value) in entries.Entries)
                if (document.Resolve(value) is { } target
                    && (category == "XObject" ? target is CosStream stream && painted.Contains(stream)
                        : category == "Font" ? target is CosDictionary font
                            && ((document.Resolve(font["Subtype"]) as CosName)?.Value != "Type3" || consumers.Contains(font))
                        : consumers.Contains(target)))
                    kept[name] = value;
            copy[category] = kept;
        }
        return copy;
    }

    /// <summary>Materializes per-page resource scopes and prunes only resources whose use can be proved.</summary>
    internal static void PrunePageResources(CosDocument document, bool allowUnverifiedResources = false)
    {
        var pages = document.GetPages();
        var unverified = 0;
        foreach (var page in pages)
        {
            if (document.Resolve(page.Resources) is not CosDictionary resources)
            {
                page.Dictionary["Resources"] = page.Resources ?? new CosDictionary();
                continue;
            }

            try
            {
                var painted = new HashSet<CosStream>(ReferenceEqualityComparer.Instance);
                var consumers = new HashSet<CosObject>(ReferenceEqualityComparer.Instance);
                PaintedImages(document, ReadPageContent(document, page), resources, null, painted, consumers);

                // Appearance streams without their own resources can use the page's scope.
                if (document.Resolve(page.Dictionary["Annots"]) is CosArray annotations)
                {
                    var pending = new Stack<CosObject?>();
                    var seen = new HashSet<CosObject>(ReferenceEqualityComparer.Instance);
                    foreach (var item in annotations.Items)
                        if (document.Resolve(item) is CosDictionary annotation) pending.Push(annotation["AP"]);
                    while (pending.TryPop(out var item))
                    {
                        if (document.Resolve(item) is not { } value || !seen.Add(value)) continue;
                        if (value is CosDictionary appearances)
                            foreach (var entry in appearances.Entries.Values) pending.Push(entry);
                        else if (value is CosStream appearance && appearance.Dictionary["Resources"] is null)
                            PaintedImages(document, CosFilters.Decode(appearance, document.Resolve), resources, null, painted, consumers,
                                boundedAppearance: appearance.Dictionary["Subtype"] is null);
                    }
                }

                page.Dictionary["Resources"] = PruneNestedResources(document, resources, new(ReferenceEqualityComparer.Instance),
                    painted, consumers, pruneFonts: false);
            }
            catch (Exception ex) when (ex is PdfException or InvalidDataException or NotSupportedException
                or ArgumentException or IndexOutOfRangeException or OverflowException)
            {
                if (MayContainRemovedContent(resources)) unverified++;
                page.Dictionary["Resources"] = resources.Clone();
            }
        }

        if (unverified > 0 && !allowUnverifiedResources)
            throw new PdfUnverifiedResourcesException(unverified);

        bool MayContainRemovedContent(CosDictionary resources)
        {
            bool HasEntries(string category) => resources[category] is not null
                && document.Resolve(resources[category]) is not CosDictionary { Entries.Count: 0 };
            return HasEntries("XObject") || HasEntries("Pattern")
                || document.Resolve(resources["ExtGState"]) is CosDictionary states
                    && states.Entries.Values.Any(value => document.Resolve(value) is CosDictionary state
                        && state["SMask"] is not null && document.Resolve(state["SMask"]) is not CosName { Value: "None" });
        }

        // Capture all effective resources first. The original shared /Pages resources would
        // otherwise remain reachable even after every leaf received its own dictionary.
        var leaves = pages.Select(p => p.Dictionary).ToHashSet();
        var nodes = new Stack<CosObject?>();
        var visited = new HashSet<CosDictionary>();
        nodes.Push(document.Catalog["Pages"]);
        while (nodes.TryPop(out var item))
        {
            if (document.Resolve(item) is not CosDictionary node || !visited.Add(node) || leaves.Contains(node)) continue;
            node["Resources"] = null;
            if (document.Resolve(node["Kids"]) is CosArray kids)
                foreach (var child in kids.Items) nodes.Push(child);
        }
    }

    private static void PruneUnusedXObjects(CosDocument source, CosDocument document, HashSet<int> markedPages)
    {
        // Compaction renumbers objects. Stream fingerprints identify original XObjects across
        // those rewrites, including originals retained through nested/shared resource scopes.
        static string Fingerprint(CosDocument doc, CosStream stream) =>
            (doc.Resolve(stream.Dictionary["Subtype"]) as CosName)?.Value + ":" + Convert.ToHexString(SHA256.HashData(stream.Data.Span));
        static IEnumerable<CosStream> XObjects(CosDocument doc, CosObject? root)
        {
            var pending = new Stack<CosObject>();
            var seen = new HashSet<CosObject>(ReferenceEqualityComparer.Instance);
            if (root is not null) pending.Push(root);
            while (pending.TryPop(out var value))
            {
                var resolved = doc.Resolve(value);
                if (resolved is null || !seen.Add(resolved)) continue;
                if (resolved is CosArray array)
                    foreach (var item in array.Items) pending.Push(item);
                var dictionary = resolved is CosStream stream ? stream.Dictionary : resolved as CosDictionary;
                if (dictionary is null) continue;
                if (resolved is CosStream xobject && ((doc.Resolve(dictionary["Subtype"]) as CosName)?.Value is "Form" or "Image"
                    || doc.Resolve(dictionary["PatternType"]) is CosInteger { Value: 1 }))
                    yield return xobject;
                foreach (var (key, child) in dictionary.Entries)
                    if (key != "Parent") pending.Push(child);
            }
        }

        var originals = new HashSet<string>(StringComparer.Ordinal);
        var sourcePages = source.GetPages();
        foreach (var index in markedPages.Where(i => i >= 0 && i < sourcePages.Count))
            foreach (var stream in XObjects(source, sourcePages[index].Resources)) originals.Add(Fingerprint(source, stream));

        var pages = document.GetPages();
        for (var index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            var pageObjects = XObjects(document, page.Resources).ToList();
            if (pageObjects.Count == 0) continue;
            if (!markedPages.Contains(index)
                && !pageObjects.Any(s => originals.Contains(Fingerprint(document, s)))) continue;
            var edit = new CosPageEdit(document, page);
            // Prove uses once in their actual execution scopes, including Type 3 glyphs.
            // Re-parsing a glyph alone would lose its inherited graphics-state font.
            var painted = new HashSet<CosStream>(ReferenceEqualityComparer.Instance);
            var consumers = new HashSet<CosObject>(ReferenceEqualityComparer.Instance);
            PaintedImages(document, ReadPageContent(document, page), edit.Resources, null, painted, consumers);
            page.Dictionary["Resources"] = PruneNestedResources(document, edit.Resources, new(ReferenceEqualityComparer.Instance), painted, consumers, pruneFonts: true);
        }
    }

    private static CosDictionary PruneNestedResources(CosDocument document, CosDictionary resources, HashSet<CosObject> active,
        HashSet<CosStream> painted, HashSet<CosObject> consumers, bool pruneFonts, int depth = 0)
    {
        if (depth > 32) throw new PdfException("Nested resource use could not be verified, so nothing was saved.");
        var copy = PruneResources(document, resources, painted, consumers, pruneFonts);

        CosObject PruneStream(CosObject value)
        {
            if (document.Resolve(value) is not CosStream form || form.Dictionary["Resources"] is null) return value;
            // Tagged streams can be addressed by structure-tree /Stm references; keep their identity.
            if (!pruneFonts && (form.Dictionary["StructParents"] is not null || form.Dictionary["StructParent"] is not null)) return value;
            if (document.Resolve(form.Dictionary["Resources"]) is not CosDictionary own)
                throw new PdfException("Form resources could not be verified, so nothing was saved.");
            if (!active.Add(form)) throw new PdfException("Cyclic resource use could not be verified, so nothing was saved.");
            var dictionary = form.Dictionary.Clone();
            dictionary["Resources"] = PruneNestedResources(document, own, active, painted, consumers, pruneFonts, depth + 1);
            active.Remove(form);
            // Never modify a shared form or either shared resource dictionary in place.
            return document.AddObject(new CosStream(dictionary, form.Data));
        }

        CosObject PruneFont(CosObject value)
        {
            if (document.Resolve(value) is not CosDictionary font
                || (document.Resolve(font["Subtype"]) as CosName)?.Value != "Type3") return value;
            if (!active.Add(font)) throw new PdfException("Cyclic resource use could not be verified, so nothing was saved.");
            var clone = font.Clone();
            var procs = new CosDictionary();
            if (document.Resolve(font["CharProcs"]) is not CosDictionary charProcs)
                throw new PdfException("Font glyphs could not be verified, so nothing was saved.");
            foreach (var (name, glyph) in charProcs.Entries)
                if (document.Resolve(glyph) is { } target && consumers.Contains(target)) procs[name] = glyph;
            clone["CharProcs"] = procs;
            if (font["Resources"] is not null)
            {
                if (document.Resolve(font["Resources"]) is not CosDictionary own)
                    throw new PdfException("Font resources could not be verified, so nothing was saved.");
                clone["Resources"] = PruneNestedResources(document, own, active, painted, consumers, pruneFonts, depth + 1);
            }
            active.Remove(font);
            return document.AddObject(clone);
        }

        if (pruneFonts && document.Resolve(copy["Font"]) is CosDictionary fonts)
        {
            var kept = fonts.Clone();
            foreach (var (name, value) in fonts.Entries) kept[name] = PruneFont(value);
            copy["Font"] = kept;
        }
        foreach (var category in new[] { "XObject", "Pattern" })
        {
            if (document.Resolve(copy[category]) is not CosDictionary entries) continue;
            var kept = entries.Clone();
            foreach (var (name, value) in entries.Entries)
                if (document.Resolve(value) is CosStream stream
                    && ((document.Resolve(stream.Dictionary["Subtype"]) as CosName)?.Value == "Form"
                        || document.Resolve(stream.Dictionary["PatternType"]) is CosInteger { Value: 1 }))
                    kept[name] = PruneStream(value);
            copy[category] = kept;
        }
        if (document.Resolve(copy["ExtGState"]) is CosDictionary states)
        {
            var kept = states.Clone();
            foreach (var (name, value) in states.Entries)
            {
                var state = ((CosDictionary)document.Resolve(value)!).Clone();
                if (pruneFonts && document.Resolve(state["Font"]) is CosArray pair)
                    state["Font"] = new CosArray([PruneFont(pair[0]), pair[1]]);
                if (document.Resolve(state["SMask"]) is CosDictionary mask)
                {
                    var clonedMask = mask.Clone();
                    clonedMask["G"] = PruneStream(mask["G"]!);
                    state["SMask"] = clonedMask;
                }
                kept[name] = state;
            }
            copy["ExtGState"] = kept;
        }
        return copy;
    }

    private static byte[] ReadPageContent(CosDocument document, CosPage page)
    {
        // CosPageEdit deliberately tolerates malformed entries for ordinary editing. Proof of
        // resource use must not silently skip an unresolved or non-stream Contents entry.
        var contents = document.Resolve(page.Dictionary["Contents"]);
        if (page.Dictionary["Contents"] is not null && contents is not CosStream
            && (contents is not CosArray array || array.Items.Any(item => document.Resolve(item) is not CosStream)))
            throw new PdfException("Page content could not be verified, so nothing was saved.");
        return new CosPageEdit(document, page).ReadContent();
    }

    private static string ImageHash(CosDocument document, CosStream stream)
    {
        var filters = document.Resolve(stream.Dictionary["Filter"]) switch
        {
            CosName name => new[] { name.Value },
            CosArray array => array.Items.Select(document.Resolve).OfType<CosName>().Select(n => n.Value).ToArray(),
            _ => [],
        };
        // JPEG/JPX/JBIG2/CCITT stay in their image encoding. Structural filters are decoded,
        // so changing compression alone cannot hide an original image from the final check.
        var structural = filters.All(f => f is "FlateDecode" or "Fl" or "LZWDecode" or "LZW"
            or "ASCIIHexDecode" or "AHx" or "ASCII85Decode" or "A85");
        return Convert.ToHexString(SHA256.HashData(structural ? CosFilters.Decode(stream, document.Resolve) : stream.Data.Span));
    }

    internal static void VerifyImages(CosDocument source, CosDocument output, HashSet<int> rasterPages, HashSet<int> markedPages)
    {
        var forbidden = new HashSet<string>(StringComparer.Ordinal);
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        void Images(CosDocument doc, CosObject? value, HashSet<string> hashes, HashSet<CosObject> seen)
        {
            value = doc.Resolve(value);
            if (value is null || !seen.Add(value)) return;
            if (value is CosArray array)
            {
                foreach (var item in array.Items) Images(doc, item, hashes, seen);
            }

            var dictionary = value is CosStream stream ? stream.Dictionary : value as CosDictionary;
            if (dictionary is null) return;
            if (value is CosStream image && (doc.Resolve(dictionary["Subtype"]) as CosName)?.Value == "Image")
            {
                hashes.Add(ImageHash(doc, image));
            }

            foreach (var (key, child) in dictionary.Entries)
            {
                if (key != "Parent") Images(doc, child, hashes, seen);
            }
        }

        var pages = source.GetPages();
        foreach (var index in rasterPages)
        {
            Images(source, pages[index].Resources, forbidden, new(ReferenceEqualityComparer.Instance));
        }

        if (forbidden.Count == 0) return;

        var resultPages = output.GetPages();
        for (var i = 0; i < resultPages.Count; i++)
        {
            if (!markedPages.Contains(i))
            {
                var edit = new CosPageEdit(output, resultPages[i]);
                PaintedImages(output, ReadPageContent(output, resultPages[i]), edit.Resources, allowed);
            }
        }

        forbidden.ExceptWith(allowed);
        foreach (var id in output.ObjectIds)
        {
            if (output.GetObject(id) is CosStream stream
                && (output.Resolve(stream.Dictionary["Subtype"]) as CosName)?.Value == "Image"
                && forbidden.Contains(ImageHash(output, stream)))
            {
                throw new PdfException("An original image survived redaction, so nothing was saved.");
            }
        }
    }

    private static void PaintedImages(CosDocument document, byte[] content, CosDictionary resources,
        HashSet<string>? hashes, HashSet<CosStream>? painted = null, HashSet<CosObject>? consumers = null,
        bool boundedAppearance = false)
    {
        var budget = 100000;
        var active = new HashSet<CosStream>(ReferenceEqualityComparer.Instance);
        static PdfException Unproven() => new("Image use could not be verified, so nothing was saved.");
        CosDictionary Scope(CosDictionary owner, CosDictionary fallback) => owner["Resources"] is null
            ? fallback : document.Resolve(owner["Resources"]) as CosDictionary ?? throw Unproven();

        CosDictionary? Category(CosDictionary scope, string name) => scope[name] is null
            ? null : document.Resolve(scope[name]) as CosDictionary ?? throw Unproven();

        void ValidateFont(CosDictionary font)
        {
            if ((document.Resolve(font["Subtype"]) as CosName)?.Value != "Type3") return;
            if (document.Resolve(font["CharProcs"]) is not CosDictionary procs
                || procs.Entries.Values.Any(p => document.Resolve(p) is not CosStream)) throw Unproven();
            if (font["Resources"] is not null && document.Resolve(font["Resources"]) is not CosDictionary) throw Unproven();
        }

        CosDictionary? StateFont(CosDictionary state)
        {
            if (state["Font"] is null) return null;
            if (document.Resolve(state["Font"]) is not CosArray { Count: 2 } pair
                || document.Resolve(pair[0]) is not CosDictionary font
                || document.Resolve(pair[1]) is not (CosInteger or CosReal)) throw Unproven();
            ValidateFont(font);
            return font;
        }

        CosStream? SoftMask(CosDictionary state)
        {
            if (state["SMask"] is null || document.Resolve(state["SMask"]) is CosName { Value: "None" }) return null;
            if (document.Resolve(state["SMask"]) is not CosDictionary mask
                || document.Resolve(mask["G"]) is not CosStream group
                || (document.Resolve(group.Dictionary["Subtype"]) as CosName)?.Value != "Form") throw Unproven();
            return group;
        }

        int PatternType(CosObject value)
        {
            var dictionary = value is CosStream stream ? stream.Dictionary : value as CosDictionary;
            return document.Resolve(dictionary?["PatternType"]) switch
            {
                CosInteger { Value: 1 } when value is CosStream => 1,
                CosInteger { Value: 2 } when value is CosDictionary => 2,
                _ => throw Unproven(),
            };
        }

        void Pattern(CosObject value, CosDictionary scope, CosDictionary? font, int depth)
        {
            consumers?.Add(value);
            if (PatternType(value) == 1)
            {
                var stream = (CosStream)value;
                ReadStream(stream, Scope(stream.Dictionary, scope), font, depth);
            }
        }

        void ReadStream(CosStream stream, CosDictionary scope, CosDictionary? font, int depth)
        {
            if (!active.Add(stream)) throw Unproven();
            Read(CosFilters.Decode(stream, document.Resolve), scope, font, depth + 1);
            active.Remove(stream);
        }

        void Glyphs(CosString text, CosDictionary font, CosDictionary scope, int depth)
        {
            // Only explicitly mapped Type 3 character codes can prove which CharProcs execute.
            var encoding = document.Resolve(font["Encoding"]) as CosDictionary;
            if (document.Resolve(encoding?["Differences"]) is not CosArray differences
                || document.Resolve(font["CharProcs"]) is not CosDictionary procs) throw Unproven();
            var names = new Dictionary<int, string>();
            var code = -1;
            foreach (var item in differences.Items.Select(document.Resolve))
            {
                if (item is CosInteger start && start.Value is >= 0 and <= 255) code = (int)start.Value;
                else if (item is CosName name && code is >= 0 and <= 255) names[code++] = name.Value;
                else throw Unproven();
            }
            var glyphResources = Scope(font, scope);
            foreach (var b in text.Bytes)
            {
                if (!names.TryGetValue(b, out var name) || document.Resolve(procs[name]) is not CosStream glyph) throw Unproven();
                consumers?.Add(glyph);
                ReadStream(glyph, glyphResources, font, depth);
            }
        }

        void Read(byte[] bytes, CosDictionary scope, CosDictionary? font, int depth, bool boundAppearance = false)
        {
            if (depth > 32) throw Unproven();
            _ = Category(scope, "XObject");
            if (Category(scope, "Font") is { } fontsInScope)
                foreach (var value in fontsInScope.Entries.Values)
                    if (document.Resolve(value) is CosDictionary candidate) ValidateFont(candidate);
                    else throw Unproven();
            var states = Category(scope, "ExtGState");
            if (states is not null)
                foreach (var value in states.Entries.Values)
                {
                    if (document.Resolve(value) is not CosDictionary state) throw Unproven();
                    _ = SoftMask(state);
                    _ = StateFont(state);
                }
            var patterns = Category(scope, "Pattern");
            if (patterns is not null)
                foreach (var value in patterns.Entries.Values)
                    _ = PatternType(document.Resolve(value) ?? throw Unproven());
            // Shading dictionaries (including their function streams) do not execute XObjects.
            if (Category(scope, "Shading") is { } shadings)
                foreach (var value in shadings.Entries.Values)
                    if (document.Resolve(value) is not (CosDictionary or CosStream)) throw Unproven();
            if (boundAppearance)
            {
                // The operation budget below is checked only after tokenization. Prove that
                // a path-only appearance uses none of these resources without allocating objects.
                if (!ContentTokenizer.MayUseResources(bytes)) return;
                ContentTokenizer.RequireBoundedAppearance(bytes);
            }
            var stack = new Stack<CosDictionary?>();
            foreach (var op in ContentTokenizer.Parse(bytes,
                name => ContentTokenizer.ResolveNamedColorSpaceComponents(document, scope, name), stopOnUncertain: true))
            {
                if (--budget < 0 || !op.InlineImageEndCertain) throw Unproven();
                switch (op.Operator)
                {
                    case "q": stack.Push(font); break;
                    case "Q":
                        if (!stack.TryPop(out font)) throw Unproven();
                        break;
                    case "gs":
                        if (op.Operands.Count != 1 || op.Operands[0] is not CosName stateName
                            || document.Resolve(states?[stateName.Value]) is not CosDictionary state) throw Unproven();
                        consumers?.Add(state);
                        if (SoftMask(state) is { } group)
                        {
                            painted?.Add(group);
                            ReadStream(group, Scope(group.Dictionary, scope), font, depth);
                        }
                        if (StateFont(state) is { } stateFont)
                        {
                            consumers?.Add(stateFont);
                            font = stateFont;
                        }
                        break;
                    case "scn" or "SCN":
                        var names = op.Operands.OfType<CosName>().ToList();
                        if (names.Count == 1 && document.Resolve(patterns?[names[0].Value]) is { } pattern)
                            Pattern(pattern, scope, font, depth);
                        else if (patterns is not null)
                            // Ambiguous selection keeps every possible tiling pattern and its uses.
                            foreach (var value in patterns.Entries.Values)
                                Pattern(document.Resolve(value) ?? throw Unproven(), scope, font, depth);
                        break;
                    case "Tf":
                        if (op.Operands.Count != 2 || op.Operands[0] is not CosName fontName
                            || op.Operands[1] is not (CosInteger or CosReal)
                            || document.Resolve(scope["Font"]) is not CosDictionary fonts
                            || document.Resolve(fonts[fontName.Value]) is not CosDictionary selected) throw Unproven();
                        font = selected;
                        consumers?.Add(selected);
                        break;
                    case "Tj" or "TJ" or "'" or "\"":
                        if (font is null) throw Unproven();
                        if ((document.Resolve(font["Subtype"]) as CosName)?.Value != "Type3") break;
                        var operand = op.Operands.Count == 0 ? null : op.Operands[^1];
                        if (operand is CosString text) Glyphs(text, font, scope, depth);
                        else if (operand is CosArray array)
                        {
                            foreach (var part in array.Items)
                                if (part is CosString segment) Glyphs(segment, font, scope, depth);
                                else if (part is not (CosInteger or CosReal)) throw Unproven();
                        }
                        else throw Unproven();
                        break;
                    case "Do":
                        if (op.Operands.Count != 1 || op.Operands[0] is not CosName name
                            || document.Resolve(scope["XObject"]) is not CosDictionary xobjects
                            || document.Resolve(xobjects[name.Value]) is not CosStream target) throw Unproven();
                        painted?.Add(target);
                        switch ((document.Resolve(target.Dictionary["Subtype"]) as CosName)?.Value)
                        {
                            case "Image":
                                // Include masks belonging to a painted image, but no unused resource aliases.
                                hashes?.Add(ImageHash(document, target));
                                foreach (var key in new[] { "SMask", "Mask" })
                                    if (document.Resolve(target.Dictionary[key]) is CosStream mask) hashes?.Add(ImageHash(document, mask));
                                break;
                            case "Form":
                                ReadStream(target, Scope(target.Dictionary, scope), font, depth);
                                break;
                            default: throw Unproven();
                        }
                        break;
                }
            }
        }

        Read(content, resources, null, 0, boundedAppearance);
    }

    internal static async Task VerifyRenderedAreasAsync(IPdfDocument document, int page, IReadOnlyList<NormalizedRect> rects, CancellationToken cancellationToken)
    {
        var size = document.PageSizes[page];
        var bitmap = await document.RenderPageAsync(page, Math.Max(1, (int)Math.Round(size.Width * ImageDpi / 72)),
            Math.Max(1, (int)Math.Round(size.Height * ImageDpi / 72)), PdfWorkPriority.Background, cancellationToken).ConfigureAwait(false);
        foreach (var r in rects)
        {
            // Skip two edge pixels where PDF antialiasing or JPEG ringing can mix with adjacent content.
            var x0 = Math.Clamp((int)Math.Ceiling(r.X * bitmap.Width) + 2, 0, bitmap.Width);
            var x1 = Math.Clamp((int)Math.Floor((r.X + r.Width) * bitmap.Width) - 2, 0, bitmap.Width);
            var y0 = Math.Clamp((int)Math.Ceiling(r.Y * bitmap.Height) + 2, 0, bitmap.Height);
            var y1 = Math.Clamp((int)Math.Floor((r.Y + r.Height) * bitmap.Height) - 2, 0, bitmap.Height);
            for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                var p = y * bitmap.Stride + x * 4;
                if (bitmap.Pixels[p] > 50 || bitmap.Pixels[p + 1] > 50 || bitmap.Pixels[p + 2] > 50)
                {
                    throw new PdfException($"The redacted area on page {page + 1} could not be verified, so nothing was saved.");
                }
            }
        }
    }
}
