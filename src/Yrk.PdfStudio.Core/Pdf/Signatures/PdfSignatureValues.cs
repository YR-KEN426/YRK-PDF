using Yrk.PdfStudio.Core.Pdf.Cos;

namespace Yrk.PdfStudio.Core.Pdf.Signatures;

/// <summary>Reads or removes signature values without changing the fields or their appearances.</summary>
internal static class PdfSignatureValues
{
    public static int Count(CosDocument document) =>
        Find(document, pdfACompatibility: false)
            .Select(field => (CosDictionary)document.Resolve(field["V"])!)
            .Concat(PermissionSignatures(document))
            .Distinct().Count();

    public static int Remove(CosDocument document, bool pdfACompatibility = false)
    {
        var removed = 0;
        var signatures = new HashSet<CosDictionary>();
        foreach (var field in Find(document, pdfACompatibility))
        {
            if (field.Entries.Remove("V", out var value)
                && (document.Resolve(value) is not CosDictionary signature || signatures.Add(signature)))
            {
                removed++;
            }
        }

        removed += PermissionSignatures(document).Count(signatures.Add);
        if (removed > 0)
        {
            var catalog = document.Catalog;
            catalog.Entries.Remove("Perms");
            if (document.Resolve(catalog["AcroForm"]) is CosDictionary form)
            {
                form.Entries.Remove("SigFlags");
            }
        }

        return removed;
    }

    private static IEnumerable<CosDictionary> PermissionSignatures(CosDocument document)
    {
        if (document.Resolve(document.Trailer["Root"]) is CosDictionary catalog
            && document.Resolve(catalog["Perms"]) is CosDictionary permissions)
        {
            if (document.Resolve(permissions["UR3"]) is CosDictionary rights) yield return rights;
            if (document.Resolve(permissions["DocMDP"]) is CosDictionary certification) yield return certification;
        }
    }

    private static IEnumerable<CosDictionary> Find(CosDocument document, bool pdfACompatibility)
    {
        if (document.Resolve(document.Trailer["Root"]) is not CosDictionary catalog
            || document.Resolve(catalog["AcroForm"]) is not CosDictionary form
            || document.Resolve(form["Fields"]) is not CosArray fields)
        {
            return [];
        }

        // PDF/A historically removed any /V on a field with an explicit /FT /Sig.
        // Compression counts populated signature dictionaries, including fields that inherit /FT.
        HashSet<CosDictionary>? visited = pdfACompatibility ? null : [];
        return Walk(fields, null, 0);

        IEnumerable<CosDictionary> Walk(CosArray nodes, string? inheritedType, int depth)
        {
            foreach (var node in nodes.Items)
            {
                if (document.Resolve(node) is not CosDictionary field || visited?.Add(field) == false)
                {
                    continue;
                }

                var type = pdfACompatibility ? (field["FT"] as CosName)?.Value
                    : (document.Resolve(field["FT"]) as CosName)?.Value ?? inheritedType;
                if (type == "Sig" && (pdfACompatibility ? field.Entries.ContainsKey("V")
                        : document.Resolve(field["V"]) is CosDictionary))
                {
                    yield return field;
                }

                if (depth < 32 && document.Resolve(field["Kids"]) is CosArray kids)
                {
                    foreach (var child in Walk(kids, type, depth + 1))
                    {
                        yield return child;
                    }
                }
            }
        }
    }
}
