using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.PdfStudio.Core.Tests;

public sealed partial class SignatureLtvTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Embedded_OCSP_covers_the_chain_offline(bool vri, bool bare)
    {
        using var pki = new TestPki();
        var signed = await PdfSigner.SignAsync(Source, new(pki.Signer));
        var pdf = StoreOcsp(signed, pki, vri, [Ocsp(pki.Signer, pki.Ca, bare: bare), Ocsp(pki.Ca, pki.Root, bare: bare)]);
        var result = Assert.Single(PdfSignatureVerifier.Verify(pdf, pki.Options()));
        Assert.True(result.IsIntact);
        Assert.True(result.RevocationChecked);
        Assert.Equal(PdfSignatureStatus.Valid, result.Status);
        Assert.Equal(PdfSignerIdentity.Trusted, result.Identity);
        Assert.False(result.IsRevocationUnchecked);
        Assert.False(result.UsesSha1); // SHA-1 CertID hashes are identifiers, not signature digests.
    }

    [Fact]
    public async Task OCSP_responder_by_name_is_accepted_offline()
    {
        using var pki = new TestPki();
        var signed = await PdfSigner.SignAsync(Source, new(pki.Signer));
        var pdf = StoreOcsp(signed, pki, false, [Ocsp(pki.Signer, pki.Ca, "by-name"), Ocsp(pki.Ca, pki.Root)]);
        var result = Assert.Single(PdfSignatureVerifier.Verify(pdf, pki.Options()));
        Assert.True(result.RevocationChecked);
        Assert.Equal(PdfSignatureStatus.Valid, result.Status);
    }

    [Theory]
    [InlineData("other-certificate")]
    [InlineData("name-hash")]
    [InlineData("key-hash")]
    [InlineData("expired")]
    [InlineData("future")]
    [InlineData("missing-next")]
    [InlineData("bad-signature")]
    [InlineData("unknown")]
    [InlineData("malformed")]
    [InlineData("trailing")]
    [InlineData("critical")]
    [InlineData("responder-id")]
    public async Task Invalid_or_unrelated_OCSP_never_establishes_coverage(string kind)
    {
        using var pki = new TestPki();
        var response = kind == "malformed" ? new byte[] { 0x30, 0x01 } : Ocsp(pki.Signer, pki.Ca, kind);
        var signed = await PdfSigner.SignAsync(Source, new(pki.Signer));
        AssertOcspControl(signed, pki);
        var pdf = StoreOcsp(signed, pki, false,
            [response, Ocsp(pki.Ca, pki.Root)]);
        var result = Assert.Single(PdfSignatureVerifier.Verify(pdf, pki.Options()));
        Assert.Equal(PdfSignatureStatus.Valid, result.Status);
        Assert.Equal(PdfSignerIdentity.Trusted, result.Identity);
        Assert.False(result.RevocationChecked);
        Assert.True(result.IsRevocationUnchecked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Validated_revoked_OCSP_overrides_good_CRL(bool vri)
    {
        using var pki = new TestPki();
        var signed = await PdfSigner.SignAsync(Source, new(pki.Signer));
        var pdf = StoreOcsp(signed, pki, vri, [Ocsp(pki.Signer, pki.Ca, "revoked"), Ocsp(pki.Ca, pki.Root)], crls: true);
        var result = Assert.Single(PdfSignatureVerifier.Verify(pdf, pki.Options()));
        Assert.True(result.IsIntact);
        Assert.True(result.RevocationChecked);
        Assert.Equal(PdfSignatureStatus.Invalid, result.Status);
        Assert.Equal(PdfSignerIdentity.Revoked, result.Identity);
    }

    [Theory]
    [InlineData("authorized", true)]
    [InlineData("no-eku", false)]
    [InlineData("wrong-issuer", false)]
    [InlineData("expired", false)]
    public async Task Delegated_OCSP_requires_issuer_authorization(string kind, bool expected)
    {
        using var pki = new TestPki();
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=OCSP responder", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        if (kind != "no-eku") request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.9") }, true));
        using var publicCert = request.Create(kind == "wrong-issuer" ? pki.Root : pki.Ca,
            DateTimeOffset.UtcNow.AddDays(-5), DateTimeOffset.UtcNow.AddDays(kind == "expired" ? -1 : 5), [7]);
        using var responder = publicCert.CopyWithPrivateKey(key);
        var signed = await PdfSigner.SignAsync(Source, new(pki.Signer));
        AssertOcspControl(signed, pki);
        var pdf = StoreOcsp(signed, pki, false,
            [Ocsp(pki.Signer, pki.Ca, responder: responder), Ocsp(pki.Ca, pki.Root)]);
        var result = Assert.Single(PdfSignatureVerifier.Verify(pdf, pki.Options()));
        Assert.Equal(expected, result.RevocationChecked);
        Assert.Equal(!expected, result.IsRevocationUnchecked);
    }

    private static void AssertOcspControl(byte[] signed, TestPki pki)
    {
        var control = StoreOcsp(signed, pki, false, [Ocsp(pki.Signer, pki.Ca), Ocsp(pki.Ca, pki.Root)]);
        Assert.True(Assert.Single(PdfSignatureVerifier.Verify(control, pki.Options())).RevocationChecked);
    }

    [Fact]
    public async Task Fully_checked_CRL_signature_retains_status_identity_and_display_state()
    {
        using var pki = new TestPki();
        var pdf = Store(await PdfSigner.SignAsync(Source, new(pki.Signer)), [pki.Root, pki.Ca],
            TestPki.Crl(pki.Ca), TestPki.Crl(pki.Root));
        var result = Assert.Single(PdfSignatureVerifier.Verify(pdf, pki.Options()));
        Assert.True(result.RevocationChecked);
        Assert.Equal(PdfSignatureStatus.Valid, result.Status);
        Assert.Equal(PdfSignerIdentity.Trusted, result.Identity);
        Assert.False(result.IsRevocationUnchecked);
        Assert.False(result.UsesSha1);
    }

    [Fact]
    public async Task SHA1_signature_is_valid_with_warning_flag()
    {
        using var pki = new TestPki();
        var pdf = await PdfSigner.SignAsync(Source, new(pki.Signer));
        // Re-sign using a legacy digest inside the existing reserved Contents hex.
        var document = CosDocument.Load(pdf);
        var form = (CosDictionary)document.Resolve(document.Catalog["AcroForm"])!;
        var field = (CosDictionary)document.Resolve(((CosArray)document.Resolve(form["Fields"])!)[0])!;
        var sig = (CosDictionary)document.Resolve(field["V"])!;
        var range = ((CosArray)sig["ByteRange"]!).Items.Cast<CosInteger>().Select(i => (int)i.Value).ToArray();
        // The replacement CMS is ordinary detached CMS, with no CAdES certificate reference.
        var subfilter = pdf.AsSpan().IndexOf("ETSI.CAdES.detached"u8);
        Assert.True(subfilter >= 0);
        "adbe.pkcs7.detached"u8.CopyTo(pdf.AsSpan(subfilter));
        // Sign the final byte ranges after changing SubFilter.
        var cms = new SignedCms(new ContentInfo([.. pdf[..range[1]], .. pdf[range[2]..(range[2] + range[3])]]), true);
        cms.ComputeSignature(new CmsSigner(pki.Signer) { IncludeOption = X509IncludeOption.EndCertOnly, DigestAlgorithm = new Oid("1.3.14.3.2.26") });
        pdf.AsSpan(range[1] + 1, range[2] - range[1] - 2).Fill((byte)'0');
        Encoding.ASCII.GetBytes(Convert.ToHexString(cms.Encode())).CopyTo(pdf.AsSpan(range[1] + 1));
        var result = Assert.Single(PdfSignatureVerifier.Verify(Store(pdf, [pki.Root, pki.Ca]), pki.Options()));
        Assert.True(result.IsIntact);
        Assert.Equal(PdfSignatureStatus.Valid, result.Status);
        Assert.True(result.UsesSha1);
    }

    [Fact]
    public async Task SHA1_validated_CRL_sets_warning_without_invalidating_signature()
    {
        using var pki = new TestPki();
        var crl = Sha1Crl(pki.Ca);
        var pdf = Store(await PdfSigner.SignAsync(Source, new(pki.Signer)), [pki.Root, pki.Ca], crl, TestPki.Crl(pki.Root));
        var result = Assert.Single(PdfSignatureVerifier.Verify(pdf, pki.Options()));
        Assert.True(result.RevocationChecked);
        Assert.Equal(PdfSignatureStatus.Valid, result.Status);
        Assert.True(result.UsesSha1);
    }

    private static byte[] Sha1Crl(X509Certificate2 issuer)
    {
        // The .NET builder deliberately cannot issue SHA-1 CRLs. Encode legacy test evidence directly.
        var algorithm = new AsnWriter(AsnEncodingRules.DER);
        using (algorithm.PushSequence()) { algorithm.WriteObjectIdentifier("1.2.840.113549.1.1.5"); algorithm.WriteNull(); }
        var tbs = new AsnWriter(AsnEncodingRules.DER);
        using (tbs.PushSequence())
        {
            tbs.WriteInteger(1);
            tbs.WriteEncodedValue(algorithm.Encode());
            tbs.WriteEncodedValue(issuer.SubjectName.RawData);
            tbs.WriteUtcTime(DateTimeOffset.UtcNow.AddDays(-1));
            tbs.WriteUtcTime(DateTimeOffset.UtcNow.AddDays(1));
        }
        using var key = issuer.GetRSAPrivateKey()!;
        var crl = new AsnWriter(AsnEncodingRules.DER);
        using (crl.PushSequence())
        {
            crl.WriteEncodedValue(tbs.Encode());
            crl.WriteEncodedValue(algorithm.Encode());
            crl.WriteBitString(key.SignData(tbs.Encode(), HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1));
        }
        return crl.Encode();
    }

    private static byte[] StoreOcsp(byte[] pdf, TestPki pki, bool vri, byte[][] ocsps, bool crls = false)
    {
        var document = CosDocument.Load(pdf);
        var update = new CosIncrementalUpdate(document);
        CosArray Streams(IEnumerable<byte[]> bytes) => new(bytes.Select(b => (CosObject)update.Add(new CosStream(new CosDictionary(), b))));
        var dss = new CosDictionary().Set("Certs", Streams([pki.Root.RawData, pki.Ca.RawData]));
        if (crls) dss.Set("CRLs", Streams([TestPki.Crl(pki.Ca), TestPki.Crl(pki.Root)]));
        if (vri)
        {
            var key = Convert.ToHexString(SHA1.HashData(SignatureContents(pdf)));
            dss.Set("VRI", new CosDictionary().Set(key, new CosDictionary().Set("OCSP", Streams(ocsps))));
        }
        else dss.Set("OCSPs", Streams(ocsps));
        update.Replace(((CosReference)document.Trailer["Root"]!).Id, document.Catalog.Clone().Set("DSS", update.Add(dss)));
        return update.Build().Bytes;
    }

    private enum OcspResponseStatus { Successful = 0 }

    private static byte[] Ocsp(X509Certificate2 certificate, X509Certificate2 issuer, string kind = "good",
        bool bare = false, X509Certificate2? responder = null)
    {
        responder ??= issuer;
        var now = DateTimeOffset.UtcNow;
        var tbs = new AsnWriter(AsnEncodingRules.DER);
        using (tbs.PushSequence())
        {
            if (kind == "by-name")
                using (tbs.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 1, true))) tbs.WriteEncodedValue(responder.SubjectName.RawData);
            else
                using (tbs.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 2, true)))
                    tbs.WriteOctetString(SHA1.HashData(kind == "responder-id" ? certificate.PublicKey.EncodedKeyValue.RawData : responder.PublicKey.EncodedKeyValue.RawData));
            tbs.WriteGeneralizedTime(now.AddMinutes(-1));
            using (tbs.PushSequence())
            using (tbs.PushSequence())
            {
                using (tbs.PushSequence())
                {
                    using (tbs.PushSequence()) { tbs.WriteObjectIdentifier("1.3.14.3.2.26"); tbs.WriteNull(); }
                    tbs.WriteOctetString(SHA1.HashData(kind == "name-hash" ? certificate.SubjectName.RawData : issuer.SubjectName.RawData));
                    tbs.WriteOctetString(SHA1.HashData(kind == "key-hash" ? certificate.PublicKey.EncodedKeyValue.RawData : issuer.PublicKey.EncodedKeyValue.RawData));
                    tbs.WriteIntegerUnsigned(kind == "other-certificate" ? new byte[] { 99 } : certificate.SerialNumberBytes.Span);
                }
                if (kind == "revoked")
                {
                    using (tbs.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 1, true))) tbs.WriteGeneralizedTime(now.AddDays(-1));
                }
                else tbs.WriteNull(new Asn1Tag(TagClass.ContextSpecific, kind == "unknown" ? 2 : 0));
                tbs.WriteGeneralizedTime(now.AddDays(kind == "future" ? 1 : -2));
                if (kind != "missing-next")
                    using (tbs.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true))) tbs.WriteGeneralizedTime(now.AddDays(kind == "expired" ? -1 : 2));
                if (kind == "critical")
                    using (tbs.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 1, true)))
                    using (tbs.PushSequence())
                    using (tbs.PushSequence())
                    { tbs.WriteObjectIdentifier("1.2.3.4"); tbs.WriteBoolean(true); tbs.WriteOctetString([]); }
            }
        }
        using var key = responder.GetRSAPrivateKey()!;
        var signature = key.SignData(tbs.Encode(), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        if (kind == "bad-signature") signature[^1] ^= 1;
        var basic = new AsnWriter(AsnEncodingRules.DER);
        using (basic.PushSequence())
        {
            basic.WriteEncodedValue(tbs.Encode());
            using (basic.PushSequence()) { basic.WriteObjectIdentifier("1.2.840.113549.1.1.11"); basic.WriteNull(); }
            basic.WriteBitString(signature);
            if (responder != issuer)
                using (basic.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true)))
                using (basic.PushSequence()) basic.WriteEncodedValue(responder.RawData);
        }
        if (bare) return basic.Encode();
        var response = new AsnWriter(AsnEncodingRules.DER);
        using (response.PushSequence())
        {
            response.WriteEnumeratedValue(OcspResponseStatus.Successful);
            using (response.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true)))
            using (response.PushSequence()) { response.WriteObjectIdentifier("1.3.6.1.5.5.7.48.1.1"); response.WriteOctetString(basic.Encode()); }
        }
        return kind == "trailing" ? [.. response.Encode(), 0] : response.Encode();
    }
}
