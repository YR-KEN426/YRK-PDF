using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Yrk.PdfStudio.Core.Pdf.Signatures;

/// <summary>Bounded, offline RFC 6960 validation. Unrecognised evidence proves nothing.</summary>
internal static class OcspValidation
{
    private static Asn1Tag Context(int value) => new(TagClass.ContextSpecific, value, true);

    internal static bool TryCheck(byte[] data, X509Certificate2 certificate, X509Certificate2 issuer,
        DateTimeOffset time, out bool revoked, IReadOnlyList<X509Certificate2>? issuerChain = null)
    {
        revoked = false;
        if (data.Length is 0 or > CrlValidation.MaxCrlBytes
            || !certificate.IssuerName.RawData.AsSpan().SequenceEqual(issuer.SubjectName.RawData)) return false;
        var certificates = new List<X509Certificate2>();
        try
        {
            var reader = new AsnReader(data, AsnEncodingRules.DER);
            var response = reader.ReadSequence();
            reader.ThrowIfNotEmpty();
            // DSS normally contains OCSPResponse; also accept a bare BasicOCSPResponse.
            if (response.PeekTag().HasSameClassAndValue(Asn1Tag.Enumerated))
            {
                if (response.ReadEnumeratedValue<ResponseStatus>() != ResponseStatus.Successful) return false;
                var wrapper = response.ReadSequence(Context(0));
                var bytes = wrapper.ReadSequence();
                if (bytes.ReadObjectIdentifier() != "1.3.6.1.5.5.7.48.1.1") return false;
                var basic = bytes.ReadOctetString();
                bytes.ThrowIfNotEmpty(); wrapper.ThrowIfNotEmpty(); response.ThrowIfNotEmpty();
                reader = new AsnReader(basic, AsnEncodingRules.DER);
                response = reader.ReadSequence();
                reader.ThrowIfNotEmpty();
            }
            var tbsBytes = response.ReadEncodedValue();
            var algorithm = response.ReadEncodedValue();
            var signature = response.ReadBitString(out var unused);
            if (unused != 0) return false;
            if (response.HasData)
            {
                var wrapper = response.ReadSequence(Context(0));
                var certs = wrapper.ReadSequence();
                while (certs.HasData)
                {
                    if (certificates.Count >= 16) return false;
                    certificates.Add(X509CertificateLoader.LoadCertificate(certs.ReadEncodedValue().Span));
                }
                wrapper.ThrowIfNotEmpty();
            }
            response.ThrowIfNotEmpty();
            var tbsReader = new AsnReader(tbsBytes, AsnEncodingRules.DER);
            var tbs = tbsReader.ReadSequence();
            tbsReader.ThrowIfNotEmpty();
            if (tbs.PeekTag().HasSameClassAndValue(Context(0)))
            {
                var version = tbs.ReadSequence(Context(0));
                if (version.ReadInteger() != 0) return false;
                version.ThrowIfNotEmpty();
            }
            var responderId = tbs.ReadEncodedValue();
            if (!certificates.Prepend(issuer).Any(c => MatchesResponder(responderId, c)
                && Authorized(c, issuer, time, issuerChain)
                && CrlValidation.VerifySignature(tbsBytes.Span, algorithm, signature, c))) return false;
            tbs.ReadGeneralizedTime(); // producedAt may follow a historical verification time.
            var responses = tbs.ReadSequence();
            var covered = false;
            var foundRevoked = false;
            while (responses.HasData)
            {
                var single = responses.ReadSequence();
                var id = single.ReadSequence();
                var hashAlgorithm = id.ReadSequence();
                var hash = hashAlgorithm.ReadObjectIdentifier() switch
                {
                    "1.3.14.3.2.26" => HashAlgorithmName.SHA1,
                    "2.16.840.1.101.3.4.2.1" => HashAlgorithmName.SHA256,
                    "2.16.840.1.101.3.4.2.2" => HashAlgorithmName.SHA384,
                    "2.16.840.1.101.3.4.2.3" => HashAlgorithmName.SHA512,
                    _ => default,
                };
                if (hashAlgorithm.HasData) hashAlgorithm.ReadNull();
                hashAlgorithm.ThrowIfNotEmpty();
                var nameHash = id.ReadOctetString();
                var keyHash = id.ReadOctetString();
                var serial = id.ReadInteger();
                id.ThrowIfNotEmpty();
                if (serial.Sign < 0) return false;
                var status = single.PeekTag();
                var isRevoked = false;
                if (status.HasSameClassAndValue(Context(1)))
                {
                    var info = single.ReadSequence(Context(1));
                    isRevoked = info.ReadGeneralizedTime() <= time;
                    if (info.HasData)
                    {
                        var reason = info.ReadSequence(Context(0));
                        reason.ReadEnumeratedBytes(); reason.ThrowIfNotEmpty();
                    }
                    info.ThrowIfNotEmpty();
                }
                else if (status.HasSameClassAndValue(Context(0)) || status.HasSameClassAndValue(Context(2)))
                    single.ReadNull(new Asn1Tag(TagClass.ContextSpecific, status.TagValue));
                else return false;
                var thisUpdate = single.ReadGeneralizedTime();
                DateTimeOffset? nextUpdate = null;
                if (single.HasData && single.PeekTag().HasSameClassAndValue(Context(0)))
                {
                    var next = single.ReadSequence(Context(0));
                    nextUpdate = next.ReadGeneralizedTime(); next.ThrowIfNotEmpty();
                }
                if (single.HasData && !ReadExtensions(single, 1)) return false;
                single.ThrowIfNotEmpty();
                if (hash != default && thisUpdate <= time && nextUpdate > time && nextUpdate > thisUpdate
                    && serial == new BigInteger(certificate.SerialNumberBytes.Span, true, true)
                    && nameHash.AsSpan().SequenceEqual(Hash(issuer.SubjectName.RawData, hash))
                    && keyHash.AsSpan().SequenceEqual(Hash(issuer.PublicKey.EncodedKeyValue.RawData, hash)))
                {
                    covered |= status.TagValue == 0 || isRevoked;
                    foundRevoked |= isRevoked;
                }
            }
            if (tbs.HasData && !ReadExtensions(tbs, 1)) return false;
            tbs.ThrowIfNotEmpty();
            revoked = foundRevoked;
            return covered;
        }
        catch (Exception ex) when (ex is AsnContentException or CryptographicException or ArgumentException)
        {
            return false;
        }
        finally
        {
            foreach (var cert in certificates) cert.Dispose();
        }
    }

    private static bool ReadExtensions(AsnReader reader, int tag)
    {
        var wrapper = reader.ReadSequence(Context(tag));
        var extensions = wrapper.ReadSequence();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (extensions.HasData)
        {
            var extension = extensions.ReadSequence();
            if (!seen.Add(extension.ReadObjectIdentifier())) return false;
            if (extension.HasData && extension.PeekTag().HasSameClassAndValue(Asn1Tag.Boolean)
                && extension.ReadBoolean()) return false; // No critical OCSP extensions are implemented.
            extension.ReadOctetString(); extension.ThrowIfNotEmpty();
        }
        wrapper.ThrowIfNotEmpty();
        return true;
    }

    private static bool MatchesResponder(ReadOnlyMemory<byte> encoded, X509Certificate2 certificate)
    {
        var reader = new AsnReader(encoded, AsnEncodingRules.DER);
        var tag = reader.PeekTag();
        if (tag.HasSameClassAndValue(Context(1)))
        {
            var name = reader.ReadSequence(Context(1));
            var matches = name.ReadEncodedValue().Span.SequenceEqual(certificate.SubjectName.RawData);
            name.ThrowIfNotEmpty(); reader.ThrowIfNotEmpty();
            return matches;
        }
        var key = reader.ReadSequence(Context(2));
        var result = key.ReadOctetString().AsSpan().SequenceEqual(Hash(certificate.PublicKey.EncodedKeyValue.RawData, HashAlgorithmName.SHA1));
        key.ThrowIfNotEmpty(); reader.ThrowIfNotEmpty();
        return result;
    }

    private static bool Authorized(X509Certificate2 responder, X509Certificate2 issuer, DateTimeOffset time,
        IReadOnlyList<X509Certificate2>? issuerChain)
    {
        if (responder.RawData.AsSpan().SequenceEqual(issuer.RawData)) return true;
        // RFC 6960 4.2.2.2: delegated responders must be issued directly by this issuer
        // and explicitly authorized for OCSP signing. Verify that link without network or new trust anchors.
        if (time.UtcDateTime < responder.NotBefore.ToUniversalTime() || time.UtcDateTime > responder.NotAfter.ToUniversalTime()
            || !responder.IssuerName.RawData.AsSpan().SequenceEqual(issuer.SubjectName.RawData)
            || !responder.Extensions.OfType<X509EnhancedKeyUsageExtension>().Any(e =>
                e.EnhancedKeyUsages.Cast<Oid>().Any(o => o.Value == "1.3.6.1.5.5.7.3.9"))
            || responder.Extensions.OfType<X509KeyUsageExtension>().Any(e => !e.KeyUsages.HasFlag(X509KeyUsageFlags.DigitalSignature))) return false;
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        var anchor = issuerChain is { Count: > 0 } ? issuerChain[^1] : issuer;
        chain.ChainPolicy.CustomTrustStore.Add(anchor);
        chain.ChainPolicy.ExtraStore.Add(issuer);
        if (issuerChain is not null)
            foreach (var cert in issuerChain) chain.ChainPolicy.ExtraStore.Add(cert);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.VerificationTime = time.UtcDateTime;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.9"));
        return chain.Build(responder) && chain.ChainElements.Count >= 2
            && chain.ChainElements[1].Certificate.RawData.AsSpan().SequenceEqual(issuer.RawData);
    }

    private static byte[] Hash(byte[] data, HashAlgorithmName algorithm)
    {
        using var hash = IncrementalHash.CreateHash(algorithm);
        hash.AppendData(data);
        return hash.GetHashAndReset();
    }

    private enum ResponseStatus { Successful = 0 }
}
