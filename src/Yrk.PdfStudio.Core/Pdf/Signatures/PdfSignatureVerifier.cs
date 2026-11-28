using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using Yrk.PdfStudio.Core.Pdf.Cos;

namespace Yrk.PdfStudio.Core.Pdf.Signatures;

/// <summary>Checks the certificate's own signature as well as its issuer and subject names.</summary>
public static class CertificateSelfSigned
{
    public static bool IsSelfSigned(X509Certificate2 certificate) => PdfSignatureVerifier.IsSelfSigned(certificate);
}

/// <summary>Finds the signature fields of a PDF and checks each signature.</summary>
public static class PdfSignatureVerifier
{
    private const int MaxFieldDepth = 32;

    private enum LaterChangeKind { SigningOnly, FormFillOnly, Other }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "Retain the public verification API parameter order for positional callers.")]
    public static async Task<IReadOnlyList<PdfSignatureInfo>> VerifyFileAsync(string path, PdfVerifyOptions? options = null, CancellationToken cancellationToken = default, string? password = null)
    {
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return await Task.Run(() => Verify(bytes, options ?? new PdfVerifyOptions(), cancellationToken, password), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The file as it was when the signature was applied (the signed revision).</summary>
    public static byte[] GetSignedRevision(byte[] file, PdfSignatureInfo signature) =>
        file.AsSpan(0, (int)Math.Min(file.Length, signature.SignedLength)).ToArray();

    /// <summary>Recovers the last readable revision before this signature, without rewriting any bytes.</summary>
    public static PdfRevisionBeforeSignatureResult GetRevisionBeforeSignature(byte[] file, PdfSignatureInfo info, string? password = null)
    {
        CosDocument document;
        try
        {
            document = CosDocument.Load(file, password);
        }
        catch (Exception ex) when (ex is not PdfException and not OutOfMemoryException and not OperationCanceledException)
        {
            return new(null, PdfRevisionFailureReason.InvalidByteRange, [], false);
        }
        try
        {
            var field = FindSignatureFields(document).FirstOrDefault(f => f.Name == info.FieldName).Field;
            if (field is null || document.Resolve(field["V"]) is not CosDictionary signature
                || !TryByteRange(document, signature, file, out var range)
                || info.ContentsOffset != range[1] || info.SignedLength != range[2] + range[3])
            {
                return new(null, PdfRevisionFailureReason.InvalidByteRange, [], false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            return new(null, PdfRevisionFailureReason.InvalidByteRange, [], false);
        }

        var options = new PdfVerifyOptions(CheckRevocation: false);
        CosDocument signed;
        try
        {
            signed = CosDocument.Load(GetSignedRevision(file, info), password);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            // A rewrite may retain a numeric ByteRange but destroy the signed revision's structure.
            return new(null, PdfRevisionFailureReason.NoEarlierRevision, [], true);
        }
        // Form values are edits too. Reuse the per-revision comparison so signing, DSS/LTV and
        // DocTimeStamp additions do not warn, but even an edit later restored still does.
        // Unreadable/unrecognized later changes are conservatively treated as lost edits.
        bool losesEdits;
        try
        {
            losesEdits = !file.AsSpan((int)info.SignedLength).Trim("\r\n\0 \t"u8).IsEmpty
                && LaterChanges(document, signed, password).Kind != LaterChangeKind.SigningOnly;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            losesEdits = true;
        }

        IReadOnlyList<PdfSignatureInfo> signatures;
        try
        {
            // Verify once: failure to enumerate lost signatures makes recovery unsafe, not a bad candidate.
            signatures = Verify(file, options, password: password);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            return new(null, PdfRevisionFailureReason.NoEarlierRevision, [], losesEdits);
        }
        var searchEnd = (int)info.ContentsOffset;
        for (var attempt = 0; attempt < 64; attempt++)
        {
            var eof = file.AsSpan(0, searchEnd).LastIndexOf("%%EOF"u8);
            if (eof < 0) break;
            searchEnd = eof;
            var cut = eof + 5;
            if (cut < file.Length && file[cut] == '\r')
            {
                cut++;
                if (cut < file.Length && file[cut] == '\n') cut++;
            }
            else if (cut < file.Length && file[cut] == '\n') cut++;
            if (cut > info.ContentsOffset) continue;

            // This is the only source of result bytes: an unchanged copy of the input prefix.
            var prefix = file.AsSpan(0, cut).ToArray();
            try
            {
                var candidate = CosDocument.Load(prefix, password);
                if (candidate.WasReconstructed || !HasRevisionFooter(candidate, eof)
                    || candidate.GetPages().Count != signed.GetPages().Count
                    || HasTargetSignature(candidate, info))
                {
                    continue;
                }

                var lost = signatures.Where(s => s.SignedLength > cut && !(s.FieldName == info.FieldName
                        && s.ContentsOffset == info.ContentsOffset && s.SignedLength == info.SignedLength))
                    .Append(info).OrderBy(s => s.SignedLength).ToArray();
                return new(prefix, null, lost, losesEdits);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                // A marker in an unfinished string/stream, or a linearized first part, is not a revision.
            }
        }

        return new(null, PdfRevisionFailureReason.NoEarlierRevision, [], losesEdits);
    }

    private static bool HasTargetSignature(CosDocument document, PdfSignatureInfo info)
    {
        foreach (var (name, field) in FindSignatureFields(document))
        {
            // Verify only produces a result when /V resolves to a dictionary. Check leaves
            // ContentsOffset and SignedLength at zero if TryByteRange fails, even with /Contents.
            if (document.Resolve(field["V"]) is not CosDictionary signature) continue;
            if (!TryByteRange(document, signature, document.Data, out var range))
            {
                if (name == info.FieldName) return true;
            }
            else if (range[1] == info.ContentsOffset && range[2] + range[3] == info.SignedLength)
            {
                return true;
            }
        }
        return false;
    }

    // CosDocument deliberately tolerates trailing junk and repairs broken xrefs. In addition to
    // WasReconstructed, require this EOF's own startxref and an xref section ending at that footer.
    // Otherwise a %%EOF in a string/stream could reuse an earlier, perfectly readable xref.
    private static bool HasRevisionFooter(CosDocument document, int eof)
    {
        var data = document.Data;
        var footer = data.AsSpan(0, eof).LastIndexOf("startxref"u8);
        if (footer < 0) return false;
        var tail = new CosParser(data) { Position = footer + 9 };
        tail.SkipWhitespace();
        if (tail.ReadInteger() != document.StartXref) return false;
        while (tail.Position < eof && CosParser.IsWhitespace(data[tail.Position])) tail.Position++;
        if (tail.Position != eof) return false;

        var seen = new HashSet<long>();
        var offset = document.StartXref;
        var endsAtFooter = false;
        while (offset > 0 && offset < footer && seen.Add(offset) && seen.Count <= 1000)
        {
            var parser = new CosParser(data, document.GetObject) { Position = (int)offset };
            parser.SkipWhitespace();
            CosDictionary trailer;
            if (parser.PeekKeyword("xref"))
            {
                parser.ExpectKeyword("xref");
                parser.SkipWhitespace();
                while (!parser.PeekKeyword("trailer"))
                {
                    var first = parser.ReadInteger();
                    parser.SkipWhitespace();
                    var count = parser.ReadInteger();
                    if (first < 0 || count < 0 || count > data.Length / 4) return false;
                    for (long i = 0; i < count; i++)
                    {
                        parser.SkipWhitespace();
                        var objectOffset = parser.ReadInteger();
                        parser.SkipWhitespace();
                        var generation = parser.ReadInteger();
                        parser.SkipWhitespace();
                        if (parser.PeekKeyword("n"))
                        {
                            // Do not let CosDocument's tolerant object-offset scanning repair this prefix.
                            if (!MatchesObject(objectOffset, first + i, generation)) return false;
                            parser.ExpectKeyword("n");
                        }
                        else parser.ExpectKeyword("f");
                    }
                    parser.SkipWhitespace();
                }
                parser.ExpectKeyword("trailer");
                if (parser.ParseObject() is not CosDictionary dictionary) return false;
                trailer = dictionary;
                if (trailer["XRefStm"] is CosInteger hybrid)
                {
                    if (hybrid.Value <= 0 || hybrid.Value >= footer) return false;
                    var hidden = new CosParser(data, document.GetObject) { Position = (int)hybrid.Value };
                    if (hidden.ParseIndirectObject().Value is not CosStream xref || !ValidXrefStream(xref)) return false;
                }
            }
            else
            {
                if (parser.ParseIndirectObject().Value is not CosStream stream
                    || !ValidXrefStream(stream)) return false;
                parser.ExpectKeyword("endobj");
                trailer = stream.Dictionary;
            }
            parser.SkipWhitespace();
            endsAtFooter |= parser.Position == footer;
            // Linearized PDFs may point to a front xref whose /Prev leads to the terminal xref.
            offset = (trailer["Prev"] as CosInteger)?.Value ?? 0;
        }
        return endsAtFooter && offset == 0;

        bool MatchesObject(long position, long number, long generation)
        {
            if (position <= 0 || position >= footer) return false;
            var obj = new CosParser(data) { Position = (int)position };
            if (obj.ReadInteger() != number) return false;
            obj.SkipWhitespace();
            if (obj.ReadInteger() != generation) return false;
            obj.ExpectKeyword("obj");
            return true;
        }

        bool ValidXrefStream(CosStream stream)
        {
            var header = stream.Dictionary;
            if (header["Type"] is not CosName { Value: "XRef" } || header["W"] is not CosArray { Count: 3 } widths) return false;
            var w = widths.Items.Select(v => v is CosInteger i ? i.Value : -1).ToArray();
            if (w.Any(n => n is < 0 or > 8) || w.Sum() == 0) return false;
            var index = header["Index"] is CosArray array ? array.Items.Select(v => v is CosInteger i ? i.Value : -1).ToArray()
                : new long[] { 0, (header["Size"] as CosInteger)?.Value ?? -1 };
            if (index.Length % 2 != 0 || index.Any(n => n < 0)) return false;
            var entries = CosFilters.Decode(stream, document.Resolve);
            var position = 0;
            for (var pair = 0; pair < index.Length; pair += 2)
            {
                if (index[pair + 1] > (entries.Length - position) / w.Sum()) return false;
                for (long i = 0; i < index[pair + 1]; i++)
                {
                    var kind = w[0] == 0 ? 1 : Read(w[0]);
                    var address = Read(w[1]);
                    var generation = Read(w[2]);
                    if (kind is < 0 or > 2 || kind == 1 && !MatchesObject(address, index[pair] + i, generation)) return false;
                }
            }
            return true;

            long Read(long width)
            {
                long value = 0;
                for (var i = 0; i < width; i++) value = (value << 8) | entries[position++];
                return value;
            }
        }
    }

    // XMP properties that editors refresh on every save; everything else must be unchanged.
    private static readonly HashSet<System.Xml.Linq.XName> VolatileXmp =
    [
        System.Xml.Linq.XName.Get("ModifyDate", "http://ns.adobe.com/xap/1.0/"),
        System.Xml.Linq.XName.Get("MetadataDate", "http://ns.adobe.com/xap/1.0/"),
        System.Xml.Linq.XName.Get("InstanceID", "http://ns.adobe.com/xap/1.0/mm/"),
        System.Xml.Linq.XName.Get("History", "http://ns.adobe.com/xap/1.0/mm/"),
        System.Xml.Linq.XName.Get("Producer", "http://ns.adobe.com/pdf/1.3/"),
    ];

    /// <summary>Canonical form of an XMP packet without its per-save properties, or null when it is not readable XML.</summary>
    private static System.Xml.Linq.XElement? NormalizedXmp(byte[] xmp)
    {
        try
        {
            using var stream = new MemoryStream(xmp);
            using var reader = System.Xml.XmlReader.Create(stream, new System.Xml.XmlReaderSettings
            { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true, IgnoreWhitespace = true });
            var root = System.Xml.Linq.XElement.Load(reader, System.Xml.Linq.LoadOptions.PreserveWhitespace);
            foreach (var element in root.DescendantsAndSelf().Where(e => VolatileXmp.Contains(e.Name)).ToList())
                if (element != root) element.Remove();
            foreach (var element in root.DescendantsAndSelf())
            {
                // Namespace declarations only choose spellings; XName already carries the full URI.
                var attributes = element.Attributes().Where(a => !a.IsNamespaceDeclaration
                    && !VolatileXmp.Contains(a.Name)
                    && a.Name != System.Xml.Linq.XName.Get("xmptk", "adobe:ns:meta/"))
                    .OrderBy(a => a.Name.NamespaceName, StringComparer.Ordinal)
                    .ThenBy(a => a.Name.LocalName, StringComparer.Ordinal).ToList();
                element.ReplaceAttributes(attributes);
            }
            var xmlSpace = System.Xml.Linq.XNamespace.Xml + "space";
            foreach (var text in root.DescendantNodes().OfType<System.Xml.Linq.XText>().ToList())
                if (string.IsNullOrWhiteSpace(text.Value)
                    && text.Ancestors().Select(e => (string?)e.Attribute(xmlSpace)).FirstOrDefault(value => value is not null) != "preserve")
                    text.Remove();
            return root;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    // The bytes the signature skips must be exactly the /Contents value of the signed revision's own dictionary.
    private static bool GapIsContentsOf(byte[] file, long[] range, CosDocument signed, CosDictionary signedSignature)
    {
        if (signed.IsEncrypted) return true;
        var hex = new System.Text.StringBuilder();
        for (var i = (int)range[1] + 1; i < range[2] - 1; i++)
        {
            if (file[i] is >= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f' or >= (byte)'A' and <= (byte)'F') hex.Append((char)file[i]);
        }
        if (hex.Length % 2 != 0) hex.Append('0');
        return signed.Resolve(signedSignature["Contents"]) is CosString contents
            && contents.Bytes.AsSpan().SequenceEqual(Convert.FromHexString(hex.ToString()));
    }

    private static bool TryByteRange(CosDocument document, CosDictionary signature, byte[] file, out long[] range)
    {
        range = (document.Resolve(signature["ByteRange"]) as CosArray)?.Items
            .Select(i => (document.Resolve(i) as CosInteger)?.Value ?? -1).ToArray() ?? [];
        if (!(range.Length == 4 && range[0] == 0 && range[1] > 0 && range[1] < file.Length
            && range[2] > range[1] && range[2] <= file.Length && range[3] >= 0 && range[3] <= file.Length - range[2]
            && file[range[1]] == '<' && file[range[2] - 1] == '>')
            // A repeated key means readers could disagree about which /Contents or /ByteRange is meant.
            || signature.HasDuplicateKeys)
        {
            return false;
        }

        // The excluded gap must be exactly one hex string (nothing else may hide in the unsigned bytes) ...
        // (checked bytewise; see GapIsContentsOf for the match with the signed dictionary)
        for (var i = (int)range[1] + 1; i < range[2] - 1; i++)
        {
            var b = file[i];
            if (b is >= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f' or >= (byte)'A' and <= (byte)'F') continue;
            if (b is not (0 or 9 or 10 or 12 or 13 or 32)) return false;
        }

        // ... that is the value of this dictionary's own /Contents key.
        var at = (int)range[1] - 1;
        while (at >= 0 && file[at] is 0 or 9 or 10 or 12 or 13 or 32) at--;
        var key = "/Contents"u8;
        if (at + 1 < key.Length || !file.AsSpan(at + 1 - key.Length, key.Length).SequenceEqual(key)
            || at + 1 - key.Length > 0 && !IsDelimiterOrSpace(file[at - key.Length]))
        {
            return false;
        }

        return true;

        static bool IsDelimiterOrSpace(byte b) => b is 0 or 9 or 10 or 12 or 13 or 32 or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']'
            or (byte)'(' or (byte)')' or (byte)'/' or (byte)'%';
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "Retain the public verification API parameter order for positional callers.")]
    public static IReadOnlyList<PdfSignatureInfo> Verify(byte[] file, PdfVerifyOptions options, CancellationToken cancellationToken = default, string? password = null)
    {
        CosDocument document;
        try
        {
            document = CosDocument.Load(file, password);
        }
        catch (PdfException)
        {
            return [];
        }

        using var validationData = DssValidationData.Read(document);
        var results = new List<PdfSignatureInfo>();
        foreach (var (name, field) in FindSignatureFields(document))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (document.Resolve(field["V"]) is CosDictionary signature)
            {
                results.Add(Check(document, file, name, field, signature, options, validationData, password));
            }
        }

        return results.OrderBy(r => r.SignedLength).ToList();
    }

    /// <summary>
    /// Whether the revisions after <paramref name="signed"/> only added long-term validation data (/DSS: certificates
    /// and revocation lists), which does not change the document. Every other object must be as it was when signed.
    /// </summary>
    private static bool OnlyValidationDataAfter(CosDocument document, CosDocument signed) =>
        OnlySignatureAndValidationDataAfter(document, signed, null, null);

    private static bool OnlySignatureAndValidationDataAfter(CosDocument document, CosDocument signed,
        HashSet<CosObjectId>? signingData, HashSet<int>? signingContent)
    {
        if ((document.Catalog["DSS"] is null && signingData is null) || document.Trailer["Root"] is not CosReference root)
        {
            return false;
        }

        if (!Same(document.Trailer["Root"], signed.Trailer["Root"])
            || signingData is null && !Same(document.Trailer["Info"], signed.Trailer["Info"])
            || !Same(document.Trailer["ID"], signed.Trailer["ID"]) && (signingData is null
                || document.Resolve(document.Trailer["ID"]) is not CosArray { Items.Count: 2 } ids
                || signed.Resolve(signed.Trailer["ID"]) is not CosArray { Items.Count: 2 } oldIds
                || !Same(ids[0], oldIds[0]) || ids.Items.Any(v => v is not CosString))
            || !Same(document.Trailer["Encrypt"], signed.Trailer["Encrypt"]))
        {
            return false;
        }

        // An object used outside /DSS is document content, even if /DSS also references it.
        var content = signingContent ?? new HashSet<int>();
        if (signingContent is null && (!CollectContent(document, content) || !CollectContent(signed, content)))
        {
            return false;
        }

        var validationData = new HashSet<CosObjectId>();
        var budget = 10000;
        if (document.Catalog["DSS"] is { } dssValue && !ValidationObject(dssValue, "DSS", 0))
        {
            return false;
        }

        // Include deleted objects, too. Removing content is not a validation-data update.
        foreach (var id in document.ObjectIds.Union(signed.ObjectIds))
        {
            if (validationData.Contains(id))
            {
                continue;
            }

            var now = document.GetObject(id);
            var then = signed.GetObject(id);
            if (signingData?.Contains(id) == true && !content.Contains(id.Number))
            {
                continue;
            }
            if (!content.Contains(id.Number) && now is CosStream { Dictionary: var header } && (header["Type"] as CosName)?.Value is "XRef" or "ObjStm")
            {
                continue; // File structure: the objects an object stream holds are compared one by one.
            }

            if (id == root.Id)
            {
                // The catalog only gained (or changed) /DSS.
                if (now is not CosDictionary catalog || then is not CosDictionary signedCatalog)
                {
                    return false;
                }

                now = catalog.Clone();
                ((CosDictionary)now)["DSS"] = null;
                then = signedCatalog.Clone();
                ((CosDictionary)then)["DSS"] = null;
                if (signingData is not null && !content.Contains(id.Number))
                {
                    ((CosDictionary)now)["AcroForm"] = null;
                    ((CosDictionary)then)["AcroForm"] = null;
                    ((CosDictionary)now)["Metadata"] = null;
                    ((CosDictionary)then)["Metadata"] = null;
                }
            }

            if (!Same(now, then))
            {
                return false;
            }
        }

        return true;

        bool ValidationObject(CosObject? value, string kind, int depth)
        {
            if (--budget < 0 || depth > 32)
            {
                return false;
            }

            if (value is CosReference reference)
            {
                if (content.Contains(reference.Id.Number))
                {
                    return false;
                }

                validationData.Add(reference.Id);
                return ValidationObject(document.GetObject(reference.Id), kind, depth + 1);
            }

            return kind switch
            {
                "DSS" => value is CosDictionary dss && dss.Entries.All(e => e.Key switch
                {
                    "Type" => e.Value is CosName { Value: "DSS" },
                    "Certs" or "CRLs" or "OCSPs" => ValidationObject(e.Value, "Array", depth + 1),
                    "VRI" => ValidationObject(e.Value, "VRI", depth + 1),
                    _ => false,
                }),
                "VRI" => value is CosDictionary vri && vri.Entries.All(e =>
                    e.Key.Length == 40 && e.Key.All(Uri.IsHexDigit) && ValidationObject(e.Value, "Entry", depth + 1)),
                "Entry" => value is CosDictionary entry && entry.Entries.All(e => e.Key switch
                {
                    "Type" => e.Value is CosName { Value: "VRI" },
                    "Cert" or "CRL" or "OCSP" => ValidationObject(e.Value, "Array", depth + 1),
                    "TU" => e.Value is CosString,
                    "TS" => ValidationObject(e.Value, "Stream", depth + 1),
                    _ => false,
                }),
                "Array" => value is CosArray array && array.Items.All(i => ValidationObject(i, "Stream", depth + 1)),
                // Do not follow arbitrary stream dictionaries (page content, actions, external files, etc.).
                "Stream" => value is CosStream stream && stream.Dictionary.Entries.All(e => e.Key switch
                {
                    "Length" => ValidationObject(e.Value, "Length", depth + 1),
                    "Filter" => ValidationObject(e.Value, "Filter", depth + 1),
                    "DecodeParms" => ValidationObject(e.Value, "DecodeParms", depth + 1),
                    _ => false,
                }),
                "Length" => value is CosInteger { Value: >= 0 },
                "Filter" => value is CosName || value is CosArray filters && filters.Items.All(i => ValidationObject(i, "FilterName", depth + 1)),
                "FilterName" => value is CosName,
                "DecodeParms" => value is CosNull || value is CosArray parameters && parameters.Items.All(i => ValidationObject(i, "DecodeParms", depth + 1))
                    || value is CosDictionary parms && parms.Entries.All(e =>
                        e.Key is "Predictor" or "Colors" or "BitsPerComponent" or "Columns" or "EarlyChange"
                        && e.Value is CosInteger),
                _ => false,
            };
        }
    }

    /// <summary>
    /// Recognizes signing containers and existing form values/widgets. Every other object is still
    /// compared by OnlyValidationDataAfter, including objects shared with document content.
    /// </summary>
    private static bool OnlySigningOrFormDataAfter(CosDocument document, CosDocument signed,
        HashSet<string> filledNames, out bool formFilled)
    {
        formFilled = false;
        var formFill = false;
        var allowed = new HashSet<CosObjectId>();
        var widgets = new HashSet<int>();
        var signedFields = new HashSet<int>();
        var fillFields = new HashSet<int>();
        var budget = 10000;
        var seenFields = new HashSet<int>();
        var graphSeen = new HashSet<CosObjectId>();
        var graphActive = new HashSet<CosObjectId>();
        var pages = document.GetPages().Select(p => p.Id).ToHashSet();

        if (!Form() || !SigningMetadata())
        {
            return false;
        }

        foreach (var page in document.GetPages())
        {
            if (signed.GetObject(page.Id) is not CosDictionary oldPage
                || !SameExcept(page.Dictionary, oldPage, "Annots")
                || !AppendOnly(page.Dictionary["Annots"], oldPage["Annots"], value =>
                    value is CosReference r && widgets.Contains(r.Id.Number)))
            {
                return false;
            }
            allowed.Add(page.Id);
        }

        var content = new HashSet<int>();
        if (budget < 0 || !ProtectedContent(document) || !ProtectedContent(signed) || !ProtectSharedAppearances())
        {
            return false;
        }
        if (!OnlySignatureAndValidationDataAfter(document, signed, allowed, content)) return false;
        formFilled = formFill;
        return true;

        bool Step(int depth) => --budget >= 0 && depth <= 32;

        // A signature added after the signed revision is "only signing" when it holds up on its own:
        // a forged widget with unreadable or non-matching contents is a modification of the document.
        bool LaterSignatureIntact(CosDictionary signature)
        {
            if (!TryByteRange(document, signature, document.Data, out var range)
                || document.Resolve(signature["Contents"]) is not CosString { Bytes.Length: > 0 } contents) return false;
            var signedData = new byte[range[1] + range[3]];
            document.Data.AsSpan(0, (int)range[1]).CopyTo(signedData);
            document.Data.AsSpan((int)range[2], (int)range[3]).CopyTo(signedData.AsSpan((int)range[1]));
            var subFilter = (document.Resolve(signature["SubFilter"]) as CosName)?.Value;
            try
            {
                if (subFilter == "ETSI.RFC3161")
                {
                    var stamp = new SignedCms();
                    stamp.Decode(TrimDer(contents.Bytes));
                    stamp.CheckSignature(verifySignatureOnly: true);
                    if (stamp.ContentInfo.ContentType.Value != "1.2.840.113549.1.9.16.1.4"
                        || !Rfc3161TimestampTokenInfo.TryDecode(stamp.ContentInfo.Content, out var info, out _)) return false;
                    var algorithm = info.HashAlgorithmId.Value switch
                    {
                        "1.3.14.3.2.26" => HashAlgorithmName.SHA1,
                        "2.16.840.1.101.3.4.2.1" => HashAlgorithmName.SHA256,
                        "2.16.840.1.101.3.4.2.2" => HashAlgorithmName.SHA384,
                        "2.16.840.1.101.3.4.2.3" => HashAlgorithmName.SHA512,
                        _ => default,
                    };
                    if (algorithm == default) return false;
                    using var hasher = IncrementalHash.CreateHash(algorithm);
                    hasher.AppendData(signedData);
                    return info.GetMessageHash().Span.SequenceEqual(hasher.GetHashAndReset());
                }
                var detached = subFilter is "adbe.pkcs7.detached" or "ETSI.CAdES.detached";
                if (!detached && subFilter != "adbe.pkcs7.sha1") return false;
                var cms = detached ? new SignedCms(new ContentInfo(signedData), detached: true) : new SignedCms();
                cms.Decode(TrimDer(contents.Bytes));
                if (cms.SignerInfos.Count == 0) return false;
                foreach (SignerInfo signer in cms.SignerInfos) signer.CheckSignature(verifySignatureOnly: true);
#pragma warning disable CA5350 // The legacy adbe.pkcs7.sha1 PDF signature format requires SHA-1 verification.
                return detached || cms.ContentInfo.Content.AsSpan().SequenceEqual(SHA1.HashData(signedData));
#pragma warning restore CA5350
            }
            catch (Exception ex) when (ex is CryptographicException or AsnContentException)
            {
                return false;
            }
        }

        void Allow(CosObject? value)
        {
            if (value is CosReference r)
            {
                allowed.Add(r.Id);
            }
        }

        bool Form()
        {
            if (document.Resolve(document.Catalog["AcroForm"]) is not CosDictionary form)
            {
                return false;
            }
            var oldForm = signed.Resolve(signed.Catalog["AcroForm"]) as CosDictionary ?? new CosDictionary();
            if (!SameExcept(form, oldForm, "Fields", "SigFlags", "DR", "DA", "NeedAppearances")
                || !GrowingResources(form["DR"], oldForm["DR"], 0)
                || !DefaultAppearance(form["DA"], oldForm["DA"])
                || document.Resolve(form["NeedAppearances"]) is not (null or CosBoolean)
                || !Graph(form["NeedAppearances"], 0, streams: false)
                || document.Resolve(form["SigFlags"]) is not (null or CosInteger { Value: >= 0 and <= 3 }))
            {
                return false;
            }
            // Only the value of /SigFlags may change; its indirect object has no other role.
            if (!UnchangedGraph(form["NeedAppearances"], oldForm["NeedAppearances"], 0, [])) formFill = true;
            Allow(document.Catalog["AcroForm"]);
            if (!Graph(form["SigFlags"], 0, streams: false))
            {
                return false;
            }
            return Fields(form["Fields"], oldForm["Fields"], null, 0);
        }

        bool DefaultAppearance(CosObject? value, CosObject? oldValue) =>
            (oldValue is null || Same(document.Resolve(value), signed.Resolve(oldValue)))
            && document.Resolve(value) is null or CosString && Graph(value, 0, streams: false);

        bool GrowingResources(CosObject? value, CosObject? oldValue, int depth)
        {
            if (!Step(depth)) return false;
            if (value is null) return oldValue is null;
            if (document.Resolve(value) is not CosDictionary current) return false;
            var old = signed.Resolve(oldValue) as CosDictionary;
            if (oldValue is not null && old is null) return false;
            Allow(value);
            if (old is not null && old.Entries.Any(e => current[e.Key] is null)) return false;
            foreach (var (key, child) in current.Entries)
            {
                var previous = old?[key];
                if (depth == 0)
                {
                    if (key == "ProcSet")
                    {
                        if (previous is not null && !Same(child, previous) || !Graph(child, depth + 1, false)) return false;
                    }
                    else if (key is "Font" or "XObject" or "ColorSpace" or "ExtGState" or "Pattern" or "Shading" or "Properties" or "Encoding")
                    {
                        if (!GrowingResources(child, previous, depth + 1)) return false;
                    }
                    else if (previous is null || !Same(child, previous)) return false;
                }
                else if (previous is not null ? !Same(child, previous) : !Graph(child, depth + 1, streams: true)) return false;
            }
            return true;
        }

        bool SigningMetadata()
        {
            var info = document.Resolve(document.Trailer["Info"]) as CosDictionary;
            var oldInfo = signed.Resolve(signed.Trailer["Info"]) as CosDictionary;
            // Acrobat may re-encode unchanged Info text (UTF-16BE to PDFDocEncoding).
            // Preserve the key set and compare decoded strings only in this dictionary.
            if (info is null ? oldInfo is not null : info.Entries.Keys.Union(oldInfo?.Entries.Keys.AsEnumerable() ?? [])
                .Where(k => k is not ("ModDate" or "Producer"))
                .Any(k => (info[k] is null) != (oldInfo?[k] is null) || !SameInfoValue(info[k], oldInfo?[k]))) return false;
            if (info is not null)
            {
                Allow(document.Trailer["Info"]);
                foreach (var key in new[] { "ModDate", "Producer" })
                    if (document.Resolve(info[key]) is not (null or CosString) || !Graph(info[key], 0, false)) return false;
                foreach (var (key, value) in info.Entries)
                {
                    if (document.Resolve(value) is not CosString || signed.Resolve(oldInfo?[key]) is not CosString) continue;
                    if (!Graph(value, 0, false)) return false;
                    Allow(oldInfo?[key]);
                }
            }
            // The app's own signing never writes XMP. Other signers (Acrobat) refresh dates, IDs and
            // history on every save, so only those properties may differ; titles, authors and the rest may not.
            var oldMetadata = signed.Catalog["Metadata"];
            if (document.Catalog["Metadata"] is not { } metadata) return oldMetadata is null;
            if (oldMetadata is null || document.Resolve(metadata) is not CosStream stream
                || signed.Resolve(oldMetadata) is not CosStream oldStream
                || stream.Dictionary["Type"] is not CosName { Value: "Metadata" }
                || stream.Dictionary["Subtype"] is not CosName { Value: "XML" }
                || !stream.Dictionary.Entries.Keys.All(k => k is "Type" or "Subtype" or "Length" or "Filter" or "DecodeParms" or "DL")
                || !Graph(metadata, 0, streams: true)) return false;
            byte[] now, then;
            try
            {
                now = CosFilters.Decode(stream, document.Resolve);
                then = CosFilters.Decode(oldStream, signed.Resolve);
            }
            catch (PdfException)
            {
                return false;
            }
            return now.AsSpan().SequenceEqual(then) || NormalizedXmp(now) is { } a
                && NormalizedXmp(then) is { } b && System.Xml.Linq.XNode.DeepEquals(a, b);
        }

        bool SameInfoValue(CosObject? value, CosObject? oldValue) =>
            document.Resolve(value) is CosString text && signed.Resolve(oldValue) is CosString oldText
                ? text.ToText() == oldText.ToText() : Same(value, oldValue);

        bool Fields(CosObject? value, CosObject? oldValue, string? inheritedType, int depth, string parentName = "")
        {
            if (!Step(depth) || document.Resolve(value) is not CosArray fields)
            {
                return false;
            }
            var old = signed.Resolve(oldValue) as CosArray ?? new CosArray();
            if (fields.Items.Count < old.Items.Count)
            {
                return false;
            }
            Allow(value);
            for (var i = 0; i < fields.Items.Count; i++)
            {
                var previous = i < old.Items.Count ? old[i] : null;
                if (previous is not null && !Same(fields[i], previous)
                    || !Field(fields[i], previous, inheritedType, depth + 1, parentName))
                {
                    return false;
                }
            }
            return true;
        }

        bool Field(CosObject value, CosObject? oldValue, string? inheritedType, int depth, string parentName)
        {
            if (!Step(depth) || value is not CosReference reference || !seenFields.Add(reference.Id.Number)
                || document.Resolve(value) is not CosDictionary field)
            {
                return false;
            }
            var old = oldValue is null ? null : signed.Resolve(oldValue) as CosDictionary;
            var type = (document.Resolve(field["FT"]) as CosName)?.Value;
            var ancestor = field;
            var parents = new HashSet<CosObjectId>();
            for (var level = 0; type is null && ancestor["Parent"] is { } parent; level++)
            {
                if (!Step(depth + level) || parent is not CosReference parentRef || !parents.Add(parentRef.Id)
                    || document.Resolve(parent) is not CosDictionary parentField) return false;
                ancestor = parentField;
                type = (document.Resolve(ancestor["FT"]) as CosName)?.Value;
            }
            type ??= inheritedType;
            var partialName = (document.Resolve(field["T"]) as CosString)?.ToText();
            var name = partialName is null ? parentName : parentName.Length == 0 ? partialName : parentName + "." + partialName;
            if (type == "Sig" && field["V"] is CosReference signatureRef
                && (old is null || signed.Resolve(old["V"]) is null or CosNull))
            {
                if (signed.GetObject(signatureRef.Id) is not CosNull
                    || document.Resolve(signatureRef) is not CosDictionary signature
                    || signature["Type"] is not CosName { Value: "Sig" or "DocTimeStamp" }
                    || document.Resolve(signature["Contents"]) is not CosString { Bytes.Length: > 0 }
                    || document.Resolve(signature["ByteRange"]) is not CosArray { Items.Count: 4 }
                    || !LaterSignatureIntact(signature)
                    || !Graph(signatureRef, depth + 1, streams: false, signatureRoot: true)
                    || old is not null && !ExistingFieldShape(field, old, "V", "AP", "Kids")
                    || old is null && !FieldShape(field))
                {
                    return false;
                }
                signedFields.Add(reference.Id.Number);
                Allow(value);
                if (!Appearance(field["AP"], depth + 1))
                {
                    return false;
                }
                if ((field["Subtype"] as CosName)?.Value == "Widget")
                {
                    if (!Widget(value, oldValue, merged: true, depth + 1))
                    {
                        return false;
                    }
                }
                if (document.Resolve(field["Kids"]) is CosArray kids)
                {
                    Allow(field["Kids"]);
                    var oldKids = old is null ? null : signed.Resolve(old["Kids"]) as CosArray;
                    if (kids.Items.Count < (oldKids?.Items.Count ?? 0))
                    {
                        return false;
                    }
                    for (var i = 0; i < kids.Items.Count; i++)
                    {
                        var previous = oldKids is not null && i < oldKids.Items.Count ? oldKids[i] : null;
                        if (previous is not null && !Same(kids[i], previous)
                            || !Widget(kids[i], previous, false, depth + 1))
                        {
                            return false;
                        }
                    }
                }
                else if (field["Kids"] is not null || old?["Kids"] is not null)
                {
                    return false;
                }
                return true;
            }

            if (old is not null && type is "Tx" or "Ch" or "Btn")
            {
                var isWidget = field["Subtype"] is CosName { Value: "Widget" };
                if (!SameExcept(field, old, isWidget ? ["V", "AP", "AS", "Kids"] : ["V", "Kids"])
                    || !FormValue(field["V"], type, depth + 1)
                    || isWidget && (!Appearance(field["AP"], depth + 1)
                        || document.Resolve(field["AS"]) is not (null or CosNull or CosName)
                        || !Graph(field["AS"], depth + 1, false))) return false;

                fillFields.Add(reference.Id.Number);
                Allow(value);
                // Compare indirect values too: unchanged references can hide a changed value or AP.
                if (!UnchangedGraph(field["V"], old["V"], depth + 1, [])
                    || isWidget && (!UnchangedGraph(field["AP"], old["AP"], depth + 1, [])
                        || !UnchangedGraph(field["AS"], old["AS"], depth + 1, [])))
                {
                    filledNames.Add(name);
                    formFill = true;
                }
                return field["Kids"] is null && old["Kids"] is null
                    || Fields(field["Kids"], old["Kids"], type, depth + 1, name);
            }

            // Existing fields retain their values and every other property. A field-tree parent
            // may only append signature fields to /Kids, following the same rule as /Fields.
            if (old is null || !SameExcept(field, old, "Kids"))
            {
                return false;
            }
            Allow(value);
            return field["Kids"] is null && old["Kids"] is null
                || Fields(field["Kids"], old["Kids"], type, depth + 1, name);
        }

        bool FormValue(CosObject? value, string type, int depth)
        {
            if (!Step(depth)) return false;
            var resolved = document.Resolve(value);
            if (!(resolved is null or CosNull
                || type == "Btn" && resolved is CosName
                || type is "Tx" or "Ch" && resolved is CosString
                || type == "Ch" && resolved is CosArray choices
                    && choices.Items.All(v => document.Resolve(v) is CosString))) return false;
            return Graph(value, depth + 1, false);
        }

        bool UnchangedGraph(CosObject? value, CosObject? oldValue, int depth, HashSet<CosObjectId> seen)
        {
            if (!Step(depth) || !Same(value, oldValue)) return false;
            if (value is CosReference r)
                return !seen.Add(r.Id) || UnchangedGraph(document.GetObject(r.Id), signed.GetObject(r.Id), depth + 1, seen);
            return value switch
            {
                CosDictionary d => d.Entries.All(e => UnchangedGraph(e.Value, ((CosDictionary)oldValue!)[e.Key], depth + 1, seen)),
                CosArray a => a.Items.Select((v, i) => UnchangedGraph(v, ((CosArray)oldValue!)[i], depth + 1, seen)).All(v => v),
                CosStream s => UnchangedGraph(s.Dictionary, ((CosStream)oldValue!).Dictionary, depth + 1, seen),
                _ => true,
            };
        }

        // Two fields may reuse an old font or appearance. Filling either field must not
        // authorize rewriting that shared object (new shared fonts are still permitted).
        bool ProtectSharedAppearances()
        {
            var owners = new Dictionary<int, int>();
            var existing = signed.ObjectIds.Select(id => id.Number).ToHashSet();
            var remaining = 100000;
            foreach (var doc in new[] { signed, document })
            foreach (var id in doc.ObjectIds)
            {
                if (doc.GetObject(id) is not CosDictionary { } field || field["Subtype"] is not CosName { Value: "Widget" }) continue;
                var pending = new Stack<(CosObject? Value, int Depth)>();
                var seen = new HashSet<CosObjectId>();
                pending.Push((field["AP"], 0));
                while (pending.TryPop(out var item))
                {
                    if (--remaining < 0 || item.Depth > 64) return false;
                    if (item.Value is CosReference r)
                    {
                        if (existing.Contains(r.Id.Number) && owners.TryGetValue(r.Id.Number, out var owner) && owner != id.Number)
                            content.Add(r.Id.Number);
                        else owners[r.Id.Number] = id.Number;
                        if (seen.Add(r.Id)) pending.Push((doc.GetObject(r.Id), item.Depth + 1));
                    }
                    else if (item.Value is CosDictionary d)
                        foreach (var v in d.Entries.Values) pending.Push((v, item.Depth + 1));
                    else if (item.Value is CosArray a)
                        foreach (var v in a.Items) pending.Push((v, item.Depth + 1));
                    else if (item.Value is CosStream s) pending.Push((s.Dictionary, item.Depth + 1));
                }
            }
            return true;
        }

        bool FieldShape(CosDictionary field) => Step(0) && field.Entries.All(e => e.Key switch
        {
            "V" or "AP" or "Kids" => true,
            "P" => e.Value is CosReference r && pages.Contains(r.Id),
            "Parent" => e.Value is CosReference,
            "Type" => e.Value is CosName { Value: "Annot" },
            "Subtype" => e.Value is CosName { Value: "Widget" },
            "FT" => e.Value is CosName { Value: "Sig" },
            "T" or "TU" or "TM" or "M" or "NM" or "DA" => document.Resolve(e.Value) is CosString && Graph(e.Value, 0, false),
            "F" or "Ff" or "StructParent" => document.Resolve(e.Value) is CosInteger { Value: >= 0 } && Graph(e.Value, 0, false),
            "Q" => document.Resolve(e.Value) is CosInteger { Value: >= 0 and <= 2 } && Graph(e.Value, 0, false),
            "MK" => WidgetDictionary(e.Value, "MK", 0),
            "BS" => WidgetDictionary(e.Value, "BS", 0),
            "Lock" => WidgetDictionary(e.Value, "Lock", 0),
            "SV" => WidgetDictionary(e.Value, "SV", 0),
            "Border" => Border(e.Value),
            "DR" => GrowingResources(e.Value, null, 0),
            "Rect" => e.Value is CosArray a && a.Items.Count == 4 && a.Items.All(n => n is CosInteger or CosReal),
            _ => false,
        });

        bool ExistingFieldShape(CosDictionary field, CosDictionary old, params string[] changing)
        {
            if (old.Entries.Any(e => !changing.Contains(e.Key) && !Same(e.Value, field[e.Key]))) return false;
            var additions = new CosDictionary();
            foreach (var (key, value) in field.Entries)
                if (old[key] is null) additions[key] = value;
            return FieldShape(additions);
        }

        bool Numbers(CosObject? value, int min, int max) => document.Resolve(value) is CosArray a
            && a.Count >= min && a.Count <= max && a.Items.All(v => document.Resolve(v) is CosInteger or CosReal)
            && Graph(value, 0, false);

        bool Border(CosObject value) => document.Resolve(value) is CosArray a && a.Count is 3 or 4
            && a.Items.Take(3).All(v => document.Resolve(v) is CosInteger or CosReal)
            && (a.Count == 3 || Numbers(a[3], 0, 64)) && Graph(value, 0, false);

        bool WidgetDictionary(CosObject value, string kind, int depth)
        {
            if (!Step(depth) || document.Resolve(value) is not CosDictionary d) return false;
            Allow(value);
            return d.Entries.All(e => (kind, e.Key) switch
            {
                ("MK", "R") => document.Resolve(e.Value) is CosInteger rotation && rotation.Value % 90 == 0 && Graph(e.Value, depth + 1, false),
                ("MK", "BC" or "BG") => Numbers(e.Value, 0, 4) && document.Resolve(e.Value) is CosArray { Count: 0 or 1 or 3 or 4 },
                ("MK", "CA" or "RC" or "AC") => document.Resolve(e.Value) is CosString && Graph(e.Value, depth + 1, false),
                ("MK", "I" or "RI" or "IX") => document.Resolve(e.Value) is CosStream s
                    && s.Dictionary["Subtype"] is CosName { Value: "Form" } && Graph(e.Value, depth + 1, true),
                ("MK", "IF") => WidgetDictionary(e.Value, "IF", depth + 1),
                ("MK", "TP") => document.Resolve(e.Value) is CosInteger { Value: >= 0 and <= 6 } && Graph(e.Value, depth + 1, false),
                ("IF", "SW" or "S") => document.Resolve(e.Value) is CosName && Graph(e.Value, depth + 1, false),
                ("IF", "A") => Numbers(e.Value, 2, 2),
                ("IF", "FB") => document.Resolve(e.Value) is CosBoolean && Graph(e.Value, depth + 1, false),
                ("BS", "Type") => document.Resolve(e.Value) is CosName { Value: "Border" } && Graph(e.Value, depth + 1, false),
                ("BS", "W") => document.Resolve(e.Value) is CosInteger or CosReal && Graph(e.Value, depth + 1, false),
                ("BS", "S") => document.Resolve(e.Value) is CosName { Value: "S" or "D" or "B" or "I" or "U" } && Graph(e.Value, depth + 1, false),
                ("BS", "D") => Numbers(e.Value, 0, 64),
                ("Lock", "Type") => document.Resolve(e.Value) is CosName { Value: "SigFieldLock" } && Graph(e.Value, depth + 1, false),
                ("Lock", "Action") => document.Resolve(e.Value) is CosName { Value: "All" or "Include" or "Exclude" } && Graph(e.Value, depth + 1, false),
                ("Lock", "P") => document.Resolve(e.Value) is CosInteger { Value: >= 1 and <= 3 } && Graph(e.Value, depth + 1, false),
                ("Lock", "Fields") => document.Resolve(e.Value) is CosArray a && a.Items.All(v => document.Resolve(v) is CosString) && Graph(e.Value, depth + 1, false),
                ("SV", "Type") => document.Resolve(e.Value) is CosName { Value: "SV" } && Graph(e.Value, depth + 1, false),
                ("SV", "Ff") => document.Resolve(e.Value) is CosInteger && Graph(e.Value, depth + 1, false),
                ("SV", "Filter") => document.Resolve(e.Value) is CosName && Graph(e.Value, depth + 1, false),
                ("SV", "SubFilter" or "DigestMethod") => document.Resolve(e.Value) is CosArray a && a.Items.All(v => document.Resolve(v) is CosName) && Graph(e.Value, depth + 1, false),
                ("SV", "Reasons" or "LegalAttestation") => document.Resolve(e.Value) is CosArray a && a.Items.All(v => document.Resolve(v) is CosString) && Graph(e.Value, depth + 1, false),
                ("SV", "V") => document.Resolve(e.Value) is CosInteger or CosReal && Graph(e.Value, depth + 1, false),
                ("SV", "MDP") => WidgetDictionary(e.Value, "SVMDP", depth + 1),
                ("SVMDP", "P") => document.Resolve(e.Value) is CosInteger { Value: >= 0 and <= 3 } && Graph(e.Value, depth + 1, false),
                ("SV", "Cert") => WidgetDictionary(e.Value, "SVCert", depth + 1),
                ("SVCert", "Type") => document.Resolve(e.Value) is CosName { Value: "SVCert" } && Graph(e.Value, depth + 1, false),
                ("SVCert", "Subject" or "Issuer" or "OID" or "KeyUsage") => document.Resolve(e.Value) is CosArray a
                    && a.Items.All(v => document.Resolve(v) is CosString) && Graph(e.Value, depth + 1, false),
                ("SVCert", "SubjectDN") => document.Resolve(e.Value) is CosArray a
                    && a.Items.All(v => document.Resolve(v) is CosDictionary dn && dn.Entries.Values.All(s => document.Resolve(s) is CosString))
                    && Graph(e.Value, depth + 1, false),
                ("SVCert", "Ff") or ("SVTimeStamp", "Ff") => document.Resolve(e.Value) is CosInteger { Value: >= 0 } && Graph(e.Value, depth + 1, false),
                ("SVCert", "URL") or ("SVTimeStamp", "URL") or ("SV", "AppearanceFilter") => document.Resolve(e.Value) is CosString && Graph(e.Value, depth + 1, false),
                ("SVCert", "URLType") => document.Resolve(e.Value) is CosName && Graph(e.Value, depth + 1, false),
                ("SV", "TimeStamp") => WidgetDictionary(e.Value, "SVTimeStamp", depth + 1),
                ("SV", "LockDocument") => document.Resolve(e.Value) is CosName { Value: "true" or "false" or "auto" } && Graph(e.Value, depth + 1, false),
                ("SV", "AddRevInfo") => document.Resolve(e.Value) is CosBoolean && Graph(e.Value, depth + 1, false),
                _ => false,
            });
        }

        bool Widget(CosObject value, CosObject? oldValue, bool merged, int depth)
        {
            if (!Step(depth) || value is not CosReference r || document.Resolve(value) is not CosDictionary widget
                || widget["Subtype"] is not CosName { Value: "Widget" }
                || widget["P"] is CosReference p && !pages.Contains(p.Id))
            {
                return false;
            }
            var old = oldValue is null ? null : signed.Resolve(oldValue) as CosDictionary;
            if (!merged && (old is null ? !FieldShape(widget) || widget["V"] is not null || widget["Kids"] is not null
                : !Same(value, oldValue) || !ExistingFieldShape(widget, old, "AP")))
            {
                return false;
            }
            widgets.Add(r.Id.Number);
            Allow(value);
            return Appearance(widget["AP"], depth + 1);
        }

        bool Appearance(CosObject? value, int depth)
        {
            if (value is null)
            {
                return true;
            }
            if (!Step(depth) || document.Resolve(value) is not CosDictionary ap
                || ap.Entries.Any(e => e.Key is not ("N" or "R" or "D")))
            {
                return false;
            }
            Allow(value);
            return ap.Entries.Values.All(v => AppearanceState(v, depth + 1));
        }

        bool AppearanceState(CosObject value, int depth)
        {
            if (!Step(depth))
            {
                return false;
            }
            return document.Resolve(value) switch
            {
                CosStream stream => stream.Dictionary["Subtype"] is CosName { Value: "Form" }
                    && Graph(value, depth + 1, streams: true),
                CosDictionary states => Graph(value, depth + 1, streams: true)
                    && states.Entries.Values.All(v => document.Resolve(v) is CosStream s
                        && s.Dictionary["Subtype"] is CosName { Value: "Form" }),
                _ => false,
            };
        }

        bool Graph(CosObject? value, int depth, bool streams, bool signatureRoot = false)
        {
            if (!Step(depth))
            {
                return false;
            }
            if (value is CosReference r)
            {
                Allow(value);
                if (graphActive.Contains(r.Id))
                {
                    return false;
                }
                if (!graphSeen.Add(r.Id))
                {
                    return true;
                }
                graphActive.Add(r.Id);
                var valid = Graph(document.GetObject(r.Id), depth + 1, streams, signatureRoot);
                graphActive.Remove(r.Id);
                return valid;
            }
            return value switch
            {
                CosDictionary d => (signatureRoot || (d["Type"] as CosName)?.Value is not
                    ("Catalog" or "Pages" or "Page" or "Annot" or "Sig" or "DocTimeStamp" or "Action"))
                    && !d.Entries.Keys.Any(k => k is "JS" or "JavaScript" or "AA" or "OpenAction")
                    && (d["S"] as CosName)?.Value is not ("JavaScript" or "Launch" or "URI" or "GoTo" or "GoToR"
                        or "SubmitForm" or "ResetForm" or "ImportData" or "Named" or "Hide" or "SetOCGState" or "Rendition")
                    && d.Entries.All(e => e.Key == "Data" && d["Type"] is CosName { Value: "SigRef" }
                        && Same(e.Value, document.Trailer["Root"]) || Graph(e.Value, depth + 1, streams)),
                CosArray a => a.Items.All(v => Graph(v, depth + 1, streams)),
                CosStream s => streams && AppearanceStreamShape(s.Dictionary) && Graph(s.Dictionary, depth + 1, streams),
                null or CosNull or CosBoolean or CosName or CosString or CosInteger or CosReal => true,
                _ => false,
            };
        }

        bool AppearanceStreamShape(CosDictionary header) => header.Entries.All(e => e.Key is
            "Type" or "Subtype" or "Length" or "Filter" or "DecodeParms" or "DL"
            or "FormType" or "BBox" or "Matrix" or "Resources" or "Group"
            or "Width" or "Height" or "BitsPerComponent" or "ColorSpace" or "Intent"
            or "ImageMask" or "Mask" or "Decode" or "Interpolate" or "SMask" or "Matte"
            or "Length1" or "Length2" or "Length3")
            && (header["Resources"] is null || document.Resolve(header["Resources"]) is CosDictionary resources
                && resources.Entries.Keys.All(k => k is "ExtGState" or "ColorSpace" or "Pattern" or "Shading"
                    or "XObject" or "Font" or "ProcSet" or "Properties"));

        bool AppendOnly(CosObject? value, CosObject? oldValue, Func<CosObject, bool> added)
        {
            var resolved = document.Resolve(value);
            var previous = signed.Resolve(oldValue);
            if (resolved is not (null or CosNull or CosArray) || previous is not (null or CosNull or CosArray))
            {
                return false;
            }
            var array = resolved as CosArray ?? new CosArray();
            var old = previous as CosArray ?? new CosArray();
            Allow(value);
            return array.Items.Count >= old.Items.Count
                && old.Items.Select((v, i) => Same(v, array[i])).All(b => b)
                && array.Items.Skip(old.Items.Count).All(added);
        }

        bool ProtectedContent(CosDocument doc)
        {
            var pending = new Stack<(CosObject? Value, string Role, int Depth)>();
            var visited = new HashSet<(CosObjectId, string)>();
            var remaining = 100000;
            pending.Push((doc.Trailer["Root"], "Catalog", 0));
            pending.Push((doc.Trailer["Info"], "Info", 0));
            pending.Push((doc.Trailer["Encrypt"], "Content", 0));
            while (pending.TryPop(out var item))
            {
                if (--remaining < 0 || item.Depth > 64)
                {
                    return false;
                }
                void Push(CosObject? v, string role) => pending.Push((v, role, item.Depth + 1));
                if (item.Value is CosReference r)
                {
                    // Destinations and link annotations also refer to pages. A page retains all
                    // properties except the checked /Annots append, regardless of that route.
                    var effectiveRole = item.Role == "Content" && Same(r, doc.Trailer["Root"]) ? "Catalog"
                        : item.Role == "Content" && pages.Contains(r.Id) ? "Pages" : item.Role;
                    if (effectiveRole == "Content")
                    {
                        content.Add(r.Id.Number); // Generational aliases cannot hide shared content.
                    }
                    if (visited.Add((r.Id, effectiveRole)))
                    {
                        var role = effectiveRole is "Field" or "Annotation" && fillFields.Contains(r.Id.Number) ? "FilledField"
                            : effectiveRole == "Field" && (signedFields.Contains(r.Id.Number) || widgets.Contains(r.Id.Number)) ? "SignedField"
                            : effectiveRole == "Annotation" && widgets.Contains(r.Id.Number) ? "SignedField" : effectiveRole;
                        Push(doc.GetObject(r.Id), role);
                    }
                }
                else if (item.Value is CosArray a)
                {
                    foreach (var v in a.Items)
                    {
                        Push(v, item.Role == "Fields" ? "Field" : item.Role == "Annots" ? "Annotation"
                            : item.Role == "Pages" ? "Pages" : "Content");
                    }
                }
                else if (item.Value is CosDictionary d)
                {
                    foreach (var (key, v) in d.Entries)
                    {
                        var role = (item.Role, key) switch
                        {
                            ("Catalog", "DSS" or "Metadata") or ("Form", "SigFlags" or "DA" or "NeedAppearances") => "Skip",
                            ("Info", "ModDate" or "Producer") => "Skip",
                            // SigningMetadata already compared these strings by decoded text.
                            // References reached from any other role remain protected content.
                            ("Info", _) when doc.Resolve(v) is CosString => "Skip",
                            ("Form", "DR") => doc == signed ? "DefaultResources" : "Skip",
                            ("DefaultResources", _) => "ResourceCategory",
                            ("Catalog", "AcroForm") => "Form",
                            ("Catalog", "Pages") or ("Pages", "Kids") => "Pages",
                            ("Pages", "Parent") => "Skip",
                            ("Pages", "Annots") => "Annots",
                            ("Form", "Fields") => "Fields",
                            ("SignedField", "V" or "AP" or "MK" or "BS" or "Border" or "Lock" or "SV" or "DR" or "DA"
                                or "F" or "Q" or "TU" or "TM" or "T" or "FT" or "Ff" or "StructParent" or "Rect" or "NM" or "M") => "Skip",
                            ("FilledField", "V") => "Skip",
                            ("FilledField", "AP" or "AS") when d["Subtype"] is CosName { Value: "Widget" } => "Skip",
                            ("SignedField" or "FilledField" or "Field" or "Annotation", "P" or "Parent") => "Skip",
                            ("SignedField" or "FilledField" or "Field", "Kids") => "Fields",
                            _ => "Content",
                        };
                        if (role != "Skip")
                        {
                            Push(v, role);
                        }
                    }
                }
                else if (item.Value is CosStream stream)
                {
                    Push(stream.Dictionary, "Content");
                }
            }
            return true;
        }
    }

    private static bool SameExcept(CosDictionary a, CosDictionary b, params string[] keys)
    {
        var x = a.Clone();
        var y = b.Clone();
        foreach (var key in keys)
        {
            x[key] = null;
            y[key] = null;
        }
        return Same(x, y);
    }

    // Check each xref revision, so changing content and restoring it in a later signing revision
    // cannot erase the warning. Select older xrefs explicitly without scanning arbitrary streams.
    private static (bool ValidationOnly, LaterChangeKind Kind, IReadOnlyList<string> FilledNames) LaterChanges(CosDocument document, CosDocument signed, string? password = null)
    {
        var current = document;
        var validationOnly = true;
        var kind = LaterChangeKind.SigningOnly;
        var filledNames = new HashSet<string>(StringComparer.Ordinal);
        var remainingBytes = 256L * 1024 * 1024;
        for (var revision = 0; revision < 128; revision++)
        {
            if (current.WasReconstructed || signed.WasReconstructed
                || current.Trailer["Prev"] is not CosInteger previous
                || previous.Value < signed.StartXref || previous.Value >= current.StartXref)
            {
                return (false, LaterChangeKind.Other, []);
            }
            CosDocument before;
            if (previous.Value == signed.StartXref)
            {
                before = signed;
            }
            else
            {
                remainingBytes -= current.StartXref;
                if (remainingBytes < 0)
                {
                    return (false, LaterChangeKind.Other, []);
                }
                using var buffer = new MemoryStream();
                buffer.Write(document.Data.AsSpan(0, checked((int)current.StartXref)));
                buffer.Write(System.Text.Encoding.ASCII.GetBytes($"\nstartxref\n{previous.Value}\n%%EOF\n"));
                try
                {
                    before = CosDocument.Load(buffer.ToArray(), password);
                }
                catch (PdfException)
                {
                    return (false, LaterChangeKind.Other, []);
                }
                if (before.WasReconstructed || before.StartXref != previous.Value)
                {
                    return (false, LaterChangeKind.Other, []);
                }
            }

            var validation = OnlyValidationDataAfter(current, before);
            validationOnly &= validation;
            if (!validation)
            {
                if (!OnlySigningOrFormDataAfter(current, before, filledNames, out var formFilled))
                    return (false, LaterChangeKind.Other, []);
                if (formFilled) kind = LaterChangeKind.FormFillOnly;
            }
            if (before == signed)
            {
                return (validationOnly, kind, filledNames.Order(StringComparer.Ordinal).ToArray());
            }
            current = before;
        }
        return (false, LaterChangeKind.Other, []);
    }

    private static bool CollectContent(CosDocument document, HashSet<int> content)
    {
        var visited = new HashSet<CosObjectId>();
        var catalog = document.Catalog.Clone();
        catalog["DSS"] = null;
        var pending = new Stack<(CosObject? Value, int Depth)>();
        pending.Push((catalog, 0));
        pending.Push((document.Trailer["Info"], 0));
        pending.Push((document.Trailer["Encrypt"], 0));
        var budget = 100000;
        while (pending.TryPop(out var item))
        {
            if (--budget < 0 || item.Depth > 64)
            {
                return false;
            }

            switch (item.Value)
            {
                case CosReference reference when visited.Add(reference.Id):
                    // CosDocument tolerates incorrect generations; aliases still identify content.
                    content.Add(reference.Id.Number);
                    // A back-reference to the catalog must not reintroduce /DSS.
                    pending.Push((Same(reference, document.Trailer["Root"]) ? catalog : document.GetObject(reference.Id), item.Depth + 1));
                    break;
                case CosDictionary dictionary:
                    foreach (var value in dictionary.Entries.Values)
                    {
                        pending.Push((value, item.Depth + 1));
                    }
                    break;
                case CosArray array:
                    foreach (var value in array.Items)
                    {
                        pending.Push((value, item.Depth + 1));
                    }
                    break;
                case CosStream stream:
                    pending.Push((stream.Dictionary, item.Depth + 1));
                    break;
            }
        }

        return true;
    }

    private static bool Same(CosObject? a, CosObject? b) => (a, b) switch
    {
        (null or CosNull, null or CosNull) => true,
        (CosBoolean x, CosBoolean y) => x.Value == y.Value,
        (CosInteger x, CosInteger y) => x.Value == y.Value,
        (CosReal x, CosReal y) => x.Value.Equals(y.Value),
        (CosInteger x, CosReal y) => x.Value == y.Value,
        (CosReal x, CosInteger y) => x.Value == y.Value,
        (CosName x, CosName y) => x.Value == y.Value,
        (CosString x, CosString y) => x.Bytes.AsSpan().SequenceEqual(y.Bytes),
        (CosReference x, CosReference y) => x.Id == y.Id,
        (CosArray x, CosArray y) => x.Items.Count == y.Items.Count && x.Items.Zip(y.Items).All(p => Same(p.First, p.Second)),
        (CosDictionary x, CosDictionary y) => x.Entries.Count == y.Entries.Count
            && x.Entries.All(e => y.Entries.TryGetValue(e.Key, out var other) && Same(e.Value, other)),
        (CosStream x, CosStream y) => Same(x.Dictionary, y.Dictionary) && x.Data.Span.SequenceEqual(y.Data.Span),
        _ => false,
    };

    private static PdfSignatureInfo Check(CosDocument document, byte[] file, string fieldName, CosDictionary field, CosDictionary signature, PdfVerifyOptions options,
        DssValidationData validationData, string? password)
    {
        var subFilter = (document.Resolve(signature["SubFilter"]) as CosName)?.Value ?? string.Empty;
        var reason = (document.Resolve(signature["Reason"]) as CosString)?.ToText();
        var location = (document.Resolve(signature["Location"]) as CosString)?.ToText();
        var claimedTime = (document.Resolve(signature["M"]) as CosString)?.ToDate();
        var claimedName = (document.Resolve(signature["Name"]) as CosString)?.ToText();
        var pageIndex = FindPage(document, field);
        var certification = PdfCertification.None;
        var isCertification = false;
        var modifiedAfterSigning = true;
        var formFilledAfterSigning = false;
        IReadOnlyList<string> filledFieldNames = [];
        long contentsOffset = 0;

        PdfSignatureInfo Result(PdfSignatureStatus status, string? problem, long signedLength = 0, bool covers = false) => new(
            fieldName, pageIndex, claimedName ?? string.Empty, null, claimedTime, false, reason, location, subFilter,
            status, false, PdfSignerIdentity.Unknown, false, covers, isCertification, signedLength, problem)
        { ContentsOffset = contentsOffset, Certification = certification, ModifiedAfterSigning = modifiedAfterSigning,
            FormFilledAfterSigning = formFilledAfterSigning, FilledFieldNames = filledFieldNames };

        // /ByteRange must cover the whole revision except exactly the /Contents hex string.
        if (!TryByteRange(document, signature, file, out var range))
        {
            return Result(PdfSignatureStatus.Invalid, "The signature's byte range is invalid.");
        }

        contentsOffset = range[1];
        var signedLength = range[2] + range[3];
        CosDocument signed;
        try
        {
            signed = CosDocument.Load(file.AsSpan(0, (int)signedLength).ToArray(), password);
        }
        catch (PdfException)
        {
            return Result(PdfSignatureStatus.Invalid, "The signed revision could not be read.", signedLength);
        }

        var signedField = FindSignatureFields(signed).FirstOrDefault(f => f.Name == fieldName).Field;
        if (signedField is null || signed.Resolve(signedField["V"]) is not CosDictionary signedSignature
            || !Same(signedSignature["ByteRange"], signature["ByteRange"]))
        {
            return Result(PdfSignatureStatus.Invalid, "The signature is missing from the signed revision.", signedLength);
        }
        if (signedSignature.HasDuplicateKeys || !GapIsContentsOf(file, range, signed, signedSignature))
        {
            return Result(PdfSignatureStatus.Invalid, "The signature's byte range is invalid.");
        }

        if (signed.Resolve(signedSignature["Reference"]) is CosArray references)
        {
            foreach (var reference in references.Items.Select(signed.Resolve).OfType<CosDictionary>())
            {
                if ((signed.Resolve(reference["TransformMethod"]) as CosName)?.Value == "DocMDP")
                {
                    isCertification = true;
                    if (signed.Resolve(reference["TransformParams"]) is CosDictionary parameters
                        && signed.Resolve(parameters["P"]) is CosInteger { Value: >= 1 and <= 3 } permission)
                    {
                        certification = (PdfCertification)permission.Value;
                    }
                }
            }
        }

        var noLaterRevision = file.AsSpan((int)signedLength).Trim("\r\n\0 \t"u8).IsEmpty;
        var changes = noLaterRevision ? (ValidationOnly: true, Kind: LaterChangeKind.SigningOnly, FilledNames: (IReadOnlyList<string>)[]) : LaterChanges(document, signed, password);
        var covers = changes.ValidationOnly;
        var forbiddenChange = !covers && certification == PdfCertification.NoChanges;
        modifiedAfterSigning = changes.Kind == LaterChangeKind.Other;
        formFilledAfterSigning = changes.Kind == LaterChangeKind.FormFillOnly;
        filledFieldNames = changes.FilledNames;
        if (document.Resolve(signature["Contents"]) is not CosString { Bytes.Length: > 0 } contents)
        {
            return Result(PdfSignatureStatus.Invalid, "The signature has no contents.", signedLength, covers);
        }

        var signedData = new byte[range[1] + range[3]];
        file.AsSpan(0, (int)range[1]).CopyTo(signedData);
        file.AsSpan((int)range[2], (int)range[3]).CopyTo(signedData.AsSpan((int)range[1]));

        var detached = subFilter is "adbe.pkcs7.detached" or "ETSI.CAdES.detached";
        if (!detached && subFilter != "adbe.pkcs7.sha1")
        {
            return Result(PdfSignatureStatus.Unsupported, $"The signature format {subFilter} is not supported.", signedLength, covers);
        }

        SignedCms cms;
        try
        {
            cms = detached ? new SignedCms(new ContentInfo(signedData), detached: true) : new SignedCms();
            cms.Decode(TrimDer(contents.Bytes));
        }
        catch (Exception ex) when (ex is CryptographicException or AsnContentException)
        {
            return Result(PdfSignatureStatus.Invalid, "The signature data is damaged.", signedLength, covers);
        }

        SignerInfo signerInfo;
        X509Certificate2? certificate;
        try
        {
            if (cms.SignerInfos.Count == 0)
            {
                return Result(PdfSignatureStatus.Invalid, "The signature has no signer.", signedLength, covers);
            }

            signerInfo = cms.SignerInfos[0];
            certificate = signerInfo.Certificate;
        }
        catch (Exception ex) when (ex is CryptographicException or AsnContentException)
        {
            // Damaged signed attributes or an unreadable embedded certificate: never a valid signature.
            return Result(PdfSignatureStatus.Invalid, "The signature data is damaged.", signedLength, covers);
        }

        var signerName = certificate?.GetNameInfo(X509NameType.SimpleName, forIssuer: false) ?? claimedName ?? string.Empty;

        string? problem = null;
        var intact = true;
        try
        {
            signerInfo.CheckSignature(verifySignatureOnly: true);
#pragma warning disable CA5350 // The legacy adbe.pkcs7.sha1 PDF signature format requires SHA-1 verification.
            if (!detached && !cms.ContentInfo.Content.AsSpan().SequenceEqual(SHA1.HashData(signedData)))
#pragma warning restore CA5350
            {
                intact = false;
            }
        }
        catch (CryptographicException)
        {
            intact = false;
        }

        if (!intact)
        {
            problem = "The document has been altered or corrupted since it was signed.";
        }
        else if (subFilter == "ETSI.CAdES.detached" && certificate is not null && !SigningCertificateMatches(signerInfo, certificate))
        {
            intact = false;
            problem = "The signer's certificate does not match the signed certificate reference.";
        }

        // A valid timestamp gives a trusted signing time; otherwise the time is the signer's claim.
        var (timestampTime, isTimestamped) = ReadTimestamp(signerInfo, options);
        var signingTime = timestampTime ?? ReadSigningTimeAttribute(signerInfo) ?? claimedTime;

        var identity = PdfSignerIdentity.Unknown;
        var revocationChecked = false;
        var crlUsesSha1 = false;
        if (certificate is not null)
        {
            try
            {
                (identity, revocationChecked, crlUsesSha1) = CheckIdentity(certificate, cms.Certificates, timestampTime, options, validationData);
            }
            catch (CryptographicException)
            {
                // A certificate the platform cannot build a chain for establishes no identity (never Valid).
            }
        }

        var status = !intact || identity == PdfSignerIdentity.Revoked || forbiddenChange
            ? PdfSignatureStatus.Invalid
            : modifiedAfterSigning ? PdfSignatureStatus.Modified
            : identity is PdfSignerIdentity.Trusted or PdfSignerIdentity.TrustedByUser
                ? PdfSignatureStatus.Valid : PdfSignatureStatus.IdentityUnknown;
        if (problem is null && identity == PdfSignerIdentity.Revoked)
        {
            problem = "The signer's certificate has been revoked.";
        }
        if (problem is null && forbiddenChange)
        {
            problem = "The document was changed after certification, which allows no changes.";
        }

        return new PdfSignatureInfo(
            fieldName, pageIndex, signerName, certificate, signingTime, isTimestamped, reason, location, subFilter,
            status, intact, identity, revocationChecked, covers, isCertification, signedLength, problem)
        { UsesSha1 = crlUsesSha1 || subFilter == "adbe.pkcs7.sha1" || signerInfo.DigestAlgorithm.Value == "1.3.14.3.2.26",
            ContentsOffset = contentsOffset, Certification = certification, ModifiedAfterSigning = modifiedAfterSigning,
            FormFilledAfterSigning = formFilledAfterSigning, FilledFieldNames = filledFieldNames };
    }

    private static (PdfSignerIdentity Identity, bool RevocationChecked, bool UsesSha1) CheckIdentity(
        X509Certificate2 certificate,
        X509Certificate2Collection extra,
        DateTimeOffset? trustedTime,
        PdfVerifyOptions options,
        DssValidationData validationData)
    {
        using var chain = new X509Chain();
        if (options.CustomTrustRoots is { } roots)
        {
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(roots);
        }
        chain.ChainPolicy.ExtraStore.AddRange(extra);
        chain.ChainPolicy.ExtraStore.AddRange(validationData.Certificates);
        // Build locally first: a complete DSS must not require network access, even when
        // online fallback is enabled. Embedded certificates supply issuers, never trust.
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.RevocationFlag = X509RevocationFlag.ExcludeRoot;
        chain.ChainPolicy.UrlRetrievalTimeout = options.NetworkTimeout ?? TimeSpan.FromSeconds(10);
        var verificationTime = trustedTime ?? DateTimeOffset.UtcNow;
        chain.ChainPolicy.VerificationTime = verificationTime.UtcDateTime;

        chain.Build(certificate);
        var issuerChain = chain.ChainElements.Cast<X509ChainElement>().Select(e => e.Certificate).ToArray();
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var dssRevoked = false;
        var usesSha1 = false;
        for (var i = 0; i + 1 < chain.ChainElements.Count; i++)
        {
            var subject = chain.ChainElements[i].Certificate;
            var issuer = chain.ChainElements[i + 1].Certificate;
            foreach (var crl in validationData.Crls)
            {
                if (CrlValidation.TryCheck(crl, subject, issuer, verificationTime, out var revoked, out var sha1))
                {
                    covered.Add(subject.Thumbprint);
                    dssRevoked |= revoked;
                    usesSha1 |= sha1;
                }
            }
            foreach (var ocsp in validationData.Ocsps)
            {
                if (OcspValidation.TryCheck(ocsp, subject, issuer, verificationTime, out var revoked,
                    issuerChain))
                {
                    covered.Add(subject.Thumbprint);
                    dssRevoked |= revoked;
                }
            }
        }
        var complete = chain.ChainElements.Count > 1 && covered.Count == chain.ChainElements.Count - 1;
        if (options.CheckRevocation && !complete && !dssRevoked)
        {
            chain.ChainPolicy.RevocationMode = X509RevocationMode.Online;
            chain.ChainPolicy.DisableCertificateDownloads = false;
            chain.Build(certificate);
        }
        var flags = ChainFlags(chain);

        const X509ChainStatusFlags revocationUnknown = X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation;
        // Ignore offline errors only for certificates whose status DSS actually established.
        var revocationChecked = true;
        for (var i = 0; i < chain.ChainElements.Count; i++)
        {
            var element = chain.ChainElements[i];
            var isRoot = i == chain.ChainElements.Count - 1
                && element.Certificate.SubjectName.RawData.AsSpan().SequenceEqual(element.Certificate.IssuerName.RawData);
            if (!isRoot && !covered.Contains(element.Certificate.Thumbprint))
            {
                revocationChecked &= options.CheckRevocation && !element.ChainElementStatus.Any(s => (s.Status & revocationUnknown) != 0);
            }
        }
        revocationChecked &= complete || options.CheckRevocation;
        revocationChecked &= (flags & X509ChainStatusFlags.PartialChain) == 0;
        if (dssRevoked)
        {
            flags |= X509ChainStatusFlags.Revoked;
            revocationChecked = true;
        }
        var identity = flags switch
        {
            _ when flags.HasFlag(X509ChainStatusFlags.Revoked) => PdfSignerIdentity.Revoked,
            _ when flags.HasFlag(X509ChainStatusFlags.NotTimeValid) => PdfSignerIdentity.Expired,
            _ when (flags & (X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.PartialChain)) != 0 => PdfSignerIdentity.Untrusted,
            _ when (flags & ~revocationUnknown) == 0 => PdfSignerIdentity.Trusted,
            _ => PdfSignerIdentity.Untrusted,
        };

        const X509ChainStatusFlags missingTrust = X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.PartialChain;
        if (identity == PdfSignerIdentity.Untrusted && (flags & missingTrust) != 0
            && (flags & ~(missingTrust | revocationUnknown)) == 0
            && options.UserTrustedCertificates.Count > 0 && IsSelfSigned(certificate)
            && !certificate.Extensions.OfType<X509KeyUsageExtension>().Any(usage =>
                (usage.KeyUsages & (X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation)) == 0)
            // A restrictive EKU must allow signing documents. Self-signed IDs from YRK, Acrobat and others use
            // Microsoft Document Signing, Adobe Authentic Documents or Email Protection; any of them is enough.
            && certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().All(eku =>
                eku.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value is
                    "1.3.6.1.4.1.311.10.3.12" or "1.2.840.113583.1.1.5" or "1.3.6.1.5.5.7.3.4" or "2.5.29.37.0")))
        {
            var signerHash = SHA256.HashData(certificate.RawData);
            var matches = options.UserTrustedCertificates.Where(candidate =>
                SHA256.HashData(candidate.RawData).AsSpan().SequenceEqual(signerHash)).ToArray();
            if (matches.Length > 0)
            {
                using var userChain = new X509Chain();
                userChain.ChainPolicy = chain.ChainPolicy.Clone();
                userChain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                userChain.ChainPolicy.CustomTrustStore.Clear();
                userChain.ChainPolicy.CustomTrustStore.AddRange(matches);
                userChain.ChainPolicy.VerificationTime = verificationTime.UtcDateTime;
                userChain.Build(certificate);
                if ((ChainFlags(userChain) & ~revocationUnknown) == 0)
                {
                    identity = PdfSignerIdentity.TrustedByUser;
                }
            }
        }
        return (identity, revocationChecked, usesSha1);
    }

    private static X509ChainStatusFlags ChainFlags(X509Chain chain) =>
        chain.ChainElements.SelectMany(e => e.ChainElementStatus).Select(s => s.Status)
            .Concat(chain.ChainStatus.Select(s => s.Status))
            .Aggregate(X509ChainStatusFlags.NoError, (all, status) => all | status);

    internal static bool IsSelfSigned(X509Certificate2 certificate)
    {
        if (!certificate.IssuerName.RawData.AsSpan().SequenceEqual(certificate.SubjectName.RawData)) return false;
        try
        {
            var reader = new AsnReader(certificate.RawData, AsnEncodingRules.DER);
            var sequence = reader.ReadSequence();
            var tbs = sequence.ReadEncodedValue();
            // RFC 5280 4.1.1.2: the signed algorithm inside tbsCertificate must match the outer one exactly.
            var tbsFields = new AsnReader(tbs, AsnEncodingRules.DER).ReadSequence();
            var versionTag = new Asn1Tag(TagClass.ContextSpecific, 0, true);
            if (tbsFields.PeekTag().HasSameClassAndValue(versionTag)) tbsFields.ReadEncodedValue();
            tbsFields.ReadInteger();
            if (!tbsFields.ReadEncodedValue().Span.SequenceEqual(sequence.PeekEncodedValue().Span)) return false;
            var algorithm = sequence.ReadSequence();
            var oid = algorithm.ReadObjectIdentifier();
            var signature = sequence.ReadBitString(out var unusedBits);
            sequence.ThrowIfNotEmpty();
            reader.ThrowIfNotEmpty();
            if (unusedBits != 0) return false;

            if (oid == "1.2.840.113549.1.1.10")
            {
                // PSS defaults to SHA-1. Require explicit, supported hash, MGF and salt parameters.
                var parameters = algorithm.ReadSequence();
                algorithm.ThrowIfNotEmpty();
                var hashParameter = parameters.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true));
                var pssHash = ReadPssHashAlgorithm(hashParameter.ReadSequence());
                hashParameter.ThrowIfNotEmpty();
                if (pssHash == default) return false;

                var maskParameter = parameters.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 1, true));
                var maskAlgorithm = maskParameter.ReadSequence();
                if (maskAlgorithm.ReadObjectIdentifier() != "1.2.840.113549.1.1.8"
                    || ReadPssHashAlgorithm(maskAlgorithm.ReadSequence()) != pssHash) return false;
                maskAlgorithm.ThrowIfNotEmpty();
                maskParameter.ThrowIfNotEmpty();

                var saltParameter = parameters.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 2, true));
                var hashLength = pssHash == HashAlgorithmName.SHA256 ? 32 : pssHash == HashAlgorithmName.SHA384 ? 48 : 64;
                if (saltParameter.ReadInteger() != hashLength) return false;
                saltParameter.ThrowIfNotEmpty();
                if (parameters.HasData)
                {
                    var trailerParameter = parameters.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 3, true));
                    if (trailerParameter.ReadInteger() != 1) return false;
                    trailerParameter.ThrowIfNotEmpty();
                }
                parameters.ThrowIfNotEmpty();
                using var rsa = certificate.GetRSAPublicKey();
                return rsa?.VerifyData(tbs.Span, signature, pssHash, RSASignaturePadding.Pss) == true;
            }

            var hash = oid switch
            {
                "1.2.840.113549.1.1.11" or "1.2.840.10045.4.3.2" => HashAlgorithmName.SHA256,
                "1.2.840.113549.1.1.12" or "1.2.840.10045.4.3.3" => HashAlgorithmName.SHA384,
                "1.2.840.113549.1.1.13" or "1.2.840.10045.4.3.4" => HashAlgorithmName.SHA512,
                _ => default,
            };
            // Unknown signature algorithms fail closed: matching names alone prove nothing.
            if (hash == default) return false;
            if (oid.StartsWith("1.2.840.113549.1.1.", StringComparison.Ordinal))
            {
                if (algorithm.HasData) algorithm.ReadNull();
                algorithm.ThrowIfNotEmpty();
                using var rsa = certificate.GetRSAPublicKey();
                return rsa?.VerifyData(tbs.Span, signature, hash, RSASignaturePadding.Pkcs1) == true;
            }
            algorithm.ThrowIfNotEmpty();
            using var ec = certificate.GetECDsaPublicKey();
            return ec?.VerifyData(tbs.Span, signature, hash, DSASignatureFormat.Rfc3279DerSequence) == true;
        }
        catch (Exception ex) when (ex is CryptographicException or AsnContentException)
        {
            return false;
        }
    }

    private static HashAlgorithmName ReadPssHashAlgorithm(AsnReader algorithm)
    {
        var hash = algorithm.ReadObjectIdentifier() switch
        {
            "2.16.840.1.101.3.4.2.1" => HashAlgorithmName.SHA256,
            "2.16.840.1.101.3.4.2.2" => HashAlgorithmName.SHA384,
            "2.16.840.1.101.3.4.2.3" => HashAlgorithmName.SHA512,
            _ => default,
        };
        if (algorithm.HasData) algorithm.ReadNull();
        algorithm.ThrowIfNotEmpty();
        return hash;
    }

    private static (DateTimeOffset? Time, bool IsTimestamped) ReadTimestamp(SignerInfo signerInfo, PdfVerifyOptions options)
    {
        foreach (var attribute in signerInfo.UnsignedAttributes)
        {
            if (attribute.Oid.Value != CadesSignature.SignatureTimeStampToken)
            {
                continue;
            }

            foreach (var value in attribute.Values)
            {
                try
                {
                    if (!Rfc3161TimestampToken.TryDecode(value.RawData, out var token, out _)
                        || !token.VerifySignatureForSignerInfo(signerInfo, out var tsa) || tsa is null
                        || !tsa.Extensions.OfType<X509EnhancedKeyUsageExtension>().Any(e =>
                            e.EnhancedKeyUsages.Cast<Oid>().Any(o => o.Value == "1.3.6.1.5.5.7.3.8")))
                    {
                        continue;
                    }

                    using var chain = new X509Chain();
                    chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.8"));
                    chain.ChainPolicy.ExtraStore.AddRange(token.AsSignedCms().Certificates);
                    chain.ChainPolicy.VerificationTime = token.TokenInfo.Timestamp.UtcDateTime;
                    chain.ChainPolicy.RevocationMode = options.CheckRevocation ? X509RevocationMode.Online : X509RevocationMode.NoCheck;
                    chain.ChainPolicy.RevocationFlag = X509RevocationFlag.ExcludeRoot;
                    chain.ChainPolicy.DisableCertificateDownloads = !options.CheckRevocation;
                    chain.ChainPolicy.UrlRetrievalTimeout = options.NetworkTimeout ?? TimeSpan.FromSeconds(10);
                    if (chain.Build(tsa))
                    {
                        return (token.TokenInfo.Timestamp, true);
                    }
                }
                catch (Exception ex) when (ex is CryptographicException or AsnContentException)
                {
                    // An untrusted or malformed token supplies no trusted signing time.
                }
            }
        }

        return (null, false);
    }

    private static DateTimeOffset? ReadSigningTimeAttribute(SignerInfo signerInfo)
    {
        foreach (var attribute in signerInfo.SignedAttributes)
        {
            foreach (var value in attribute.Values)
            {
                if (value is Pkcs9SigningTime time)
                {
                    return new DateTimeOffset(time.SigningTime);
                }
            }
        }

        return null;
    }

    /// <summary>Checks the ESS signing-certificate(-v2) attribute, when present, against the signer's certificate.</summary>
    private static bool SigningCertificateMatches(SignerInfo signerInfo, X509Certificate2 certificate)
    {
        foreach (var attribute in signerInfo.SignedAttributes)
        {
            if (attribute.Oid.Value != CadesSignature.SigningCertificateV2)
            {
                continue;
            }

            try
            {
                var reader = new AsnReader(attribute.Values[0].RawData, AsnEncodingRules.DER);
                var certIds = reader.ReadSequence().ReadSequence();
                var first = certIds.ReadSequence();
                var algorithm = HashAlgorithmName.SHA256;
                if (first.PeekTag().TagValue == (int)UniversalTagNumber.Sequence)
                {
                    algorithm = first.ReadSequence().ReadObjectIdentifier() switch
                    {
                        "2.16.840.1.101.3.4.2.2" => HashAlgorithmName.SHA384,
                        "2.16.840.1.101.3.4.2.3" => HashAlgorithmName.SHA512,
                        "1.3.14.3.2.26" => HashAlgorithmName.SHA1,
                        _ => HashAlgorithmName.SHA256,
                    };
                }

                var expected = first.ReadOctetString();
                using var hash = IncrementalHash.CreateHash(algorithm);
                hash.AppendData(certificate.RawData);
                return hash.GetHashAndReset().AsSpan().SequenceEqual(expected);
            }
            catch (AsnContentException)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>/Contents is zero-padded; cut it to the length of the DER structure.</summary>
    private static byte[] TrimDer(byte[] data)
    {
        try
        {
            AsnDecoder.ReadEncodedValue(data, AsnEncodingRules.BER, out _, out _, out var consumed);
            return data.AsSpan(0, consumed).ToArray();
        }
        catch (AsnContentException)
        {
            return data;
        }
    }

    private static IEnumerable<(string Name, CosDictionary Field)> FindSignatureFields(CosDocument document)
    {
        CosDictionary catalog;
        try
        {
            catalog = document.Catalog;
        }
        catch (PdfException)
        {
            yield break; // A readable file without a catalog has no signature fields.
        }

        if (document.Resolve(catalog["AcroForm"]) is not CosDictionary acroForm
            || document.Resolve(acroForm["Fields"]) is not CosArray fields)
        {
            yield break;
        }

        var visited = new HashSet<CosObjectId>();
        var stack = new Stack<(CosObject Node, string Parent, string? FieldType, int Depth)>();
        foreach (var field in fields.Items.AsEnumerable().Reverse())
        {
            stack.Push((field, string.Empty, null, 0));
        }

        while (stack.Count > 0)
        {
            var (node, parent, inheritedType, depth) = stack.Pop();
            if (depth > MaxFieldDepth || (node is CosReference r && !visited.Add(r.Id)) || document.Resolve(node) is not CosDictionary dictionary)
            {
                continue;
            }

            var partial = (document.Resolve(dictionary["T"]) as CosString)?.ToText();
            var name = partial is null ? parent : parent.Length == 0 ? partial : parent + "." + partial;
            var type = (document.Resolve(dictionary["FT"]) as CosName)?.Value ?? inheritedType;
            if (type == "Sig" && dictionary["V"] is not null)
            {
                yield return (name, dictionary);
                continue;
            }

            if (document.Resolve(dictionary["Kids"]) is CosArray kids)
            {
                foreach (var kid in kids.Items.AsEnumerable().Reverse())
                {
                    stack.Push((kid, name, type, depth + 1));
                }
            }
        }
    }

    private static int? FindPage(CosDocument document, CosDictionary field)
    {
        var pages = document.GetPages();
        if (field["P"] is CosReference pageRef)
        {
            var index = pages.ToList().FindIndex(p => p.Id == pageRef.Id);
            if (index >= 0)
            {
                return index;
            }
        }

        // Fall back to finding the widget (the field itself or its first kid) in the pages' /Annots.
        for (var i = 0; i < pages.Count; i++)
        {
            if (document.Resolve(pages[i].Dictionary["Annots"]) is CosArray annots
                && annots.Items.Any(a => ReferenceEquals(document.Resolve(a), field)))
            {
                return i;
            }
        }

        return null;
    }
}
