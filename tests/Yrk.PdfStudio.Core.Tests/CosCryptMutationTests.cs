using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Security;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class CosCryptMutationTests
{
    private static readonly byte[] Plain = "independent ciphertext: ภาษาไทย"u8.ToArray();
    private static readonly CosObjectId ObjectId = new(0x123456, 0x1234);

    [Theory]
    [InlineData("clone")]
    [InlineData("encrypt")]
    [InlineData("remap")]
    [InlineData("crypt-encrypt")]
    [InlineData("crypt-decrypt")]
    public void Dictionary_copies_preserve_duplicate_key_evidence(string operation)
    {
        foreach (var duplicate in new[] { false, true })
        {
            var dictionary = new CosDictionary { HasDuplicateKeys = duplicate };
            dictionary.Set("Value", new CosInteger(7));
            var copy = operation switch
            {
                "clone" => dictionary.Clone(),
                "encrypt" => Assert.IsType<CosDictionary>(new CosEncryption(new byte[32], new CosDictionary())
                    .EncryptObject(dictionary, ObjectId)),
                "crypt-encrypt" => Assert.IsType<CosDictionary>(Open(new StandardSecurityFixture(6), "owner")
                    .EncryptObject(dictionary, ObjectId)),
                "crypt-decrypt" => Assert.IsType<CosDictionary>(Open(new StandardSecurityFixture(6), "owner")
                    .Decrypt(dictionary, ObjectId)),
                _ => Assert.IsType<CosDictionary>(typeof(CosCompactWriter).GetMethod("RemapDictionary",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                    .Invoke(null, [dictionary, new Dictionary<CosObjectId, int>()])),
            };
            Assert.NotSame(dictionary, copy);
            Assert.Equal(7, Assert.IsType<CosInteger>(copy["Value"]).Value);
            Assert.Equal(duplicate, copy.HasDuplicateKeys);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Complete_pdf_files_unlock_and_expose_decrypted_strings_and_page_streams(int revision)
    {
        var fixture = new StandardSecurityFixture(revision);
        var pdf = fixture.CreatePdf();
        foreach (var password in new[] { "reader", "owner" })
        {
            var document = CosDocument.Load(pdf, password);
            Assert.False(document.IsLocked);
            Assert.False(document.WasReconstructed);
            var info = Assert.IsType<CosDictionary>(document.GetObject(new CosObjectId(6, 0)));
            Assert.Equal("fixture title", Assert.IsType<CosString>(info["Title"]).ToText());
            Assert.Equal("q 0 0 10 10 re f Q"u8.ToArray(), Assert.IsType<CosStream>(document.GetObject(new CosObjectId(4, 0))).Data.ToArray());
        }
        Assert.Throws<PdfPasswordRequiredException>(() => CosDocument.Load(pdf, "wrong"));
        Assert.True(CosDocument.Load(pdf).IsLocked);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Each_revision_authenticates_both_roles_and_decrypts_independent_ciphertext(int revision)
    {
        var fixture = new StandardSecurityFixture(revision);
        var cipher = fixture.Cipher(Plain, ObjectId);
        foreach (var (password, owner) in new[] { ("reader", false), ("owner", true) })
        {
            var crypt = Open(fixture, password);
            Assert.Equal(owner, crypt.IsOwner);
            Assert.Equal(owner ? PdfPermissions.All : PdfPermissions.All & ~PdfPermissions.Copy, crypt.Permissions);
            Assert.Equal(revision >= 5, crypt.DeclaresAes256);
            Assert.Equal(Plain, Bytes(crypt.Decrypt(new CosString(cipher), ObjectId)));
            Assert.Equal(Plain, Assert.IsType<CosStream>(crypt.Decrypt(new CosStream(new CosDictionary(), cipher), ObjectId)).Data.ToArray());
        }
        Assert.Null(CosCrypt.Open(fixture.Encrypt, fixture.Trailer, "wrong"));
        Assert.Null(CosCrypt.Open(fixture.Encrypt, fixture.Trailer, ""));
        Assert.Null(CosCrypt.Open(fixture.Encrypt, fixture.Trailer, null));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Empty_user_password_opens_with_null_without_owner_privileges(int revision)
    {
        var fixture = new StandardSecurityFixture(revision, user: "");
        Assert.False(Open(fixture, null).IsOwner);
        Assert.False(Open(fixture, "").IsOwner);
        Assert.True(Open(fixture, "owner").IsOwner);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Thai_utf8_passwords_unlock_both_roles(int revision)
    {
        var fixture = new StandardSecurityFixture(revision, "รหัสผู้ใช้", "รหัสเจ้าของ", utf8: true);
        Assert.Equal(Plain, Bytes(Open(fixture, "รหัสผู้ใช้").Decrypt(new CosString(fixture.Cipher(Plain, ObjectId)), ObjectId)));
        Assert.True(Open(fixture, "รหัสเจ้าของ").IsOwner);
        Assert.Null(CosCrypt.Open(fixture.Encrypt, fixture.Trailer, "รหัสผิด"));
    }

    [Theory]
    [InlineData(2, 32)]
    [InlineData(3, 32)]
    [InlineData(4, 32)]
    [InlineData(5, 127)]
    [InlineData(6, 127)]
    public void Password_bytes_after_the_revision_limit_do_not_change_authentication(int revision, int limit)
    {
        var password = new string('a', limit);
        var owner = new string('b', limit);
        var fixture = new StandardSecurityFixture(revision, password, owner);
        Assert.False(Open(fixture, password + "ignored").IsOwner);
        Assert.False(Open(fixture, password).IsOwner);
        Assert.True(Open(fixture, owner + "ignored").IsOwner);
        Assert.True(Open(fixture, owner).IsOwner);
        Assert.Null(CosCrypt.Open(fixture.Encrypt, fixture.Trailer, password[..^1]));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public void Modern_passwords_normalize_and_truncate_utf8_bytes_instead_of_characters(int revision)
    {
        var password = new string('ก', 43); // 129 UTF-8 bytes, truncated inside the last character.
        var fixture = new StandardSecurityFixture(revision, password, "ＯＷＮＥＲ");
        Assert.False(Open(fixture, password + "ignored").IsOwner);
        Assert.True(Open(fixture, "OWNER").IsOwner);
        Assert.Null(CosCrypt.Open(fixture.Encrypt, fixture.Trailer, new string('ก', 42)));
    }

    [Theory]
    [InlineData(2, 5, 128)]
    [InlineData(3, 5, 40)]
    [InlineData(3, 7, 56)]
    [InlineData(3, 16, 128)]
    [InlineData(3, 5, -8)]
    [InlineData(3, 16, 512)]
    [InlineData(4, 16, 40)]
    public void Key_length_uses_revision_rules_and_clamps_legacy_lengths(int revision, int keyBytes, int declared)
    {
        var fixture = new StandardSecurityFixture(revision, keyBytes: keyBytes, declaredLength: declared);
        foreach (var password in new[] { "reader", "owner" })
            Assert.Equal(Plain, Bytes(Open(fixture, password).Decrypt(new CosString(fixture.Cipher(Plain, ObjectId)), ObjectId)));
    }

    [Fact]
    public void Missing_legacy_fields_use_the_documented_defaults()
    {
        var fixture = new StandardSecurityFixture(2, permissions: -1);
        foreach (var field in new[] { "R", "V", "Length", "P", "EncryptMetadata" }) fixture.Encrypt[field] = null;
        Assert.False(Open(fixture, "reader").IsOwner);
        Assert.Equal(PdfPermissions.All, Open(fixture, "reader").Permissions);
        var r3 = new StandardSecurityFixture(3, keyBytes: 5);
        r3.Encrypt["Length"] = null;
        Assert.Equal(Plain, Bytes(Open(r3, "reader").Decrypt(new CosString(r3.Cipher(Plain, ObjectId)), ObjectId)));
        var r4 = new StandardSecurityFixture(4);
        r4.Encrypt["EncryptMetadata"] = null;
        var metadata = new CosStream(new CosDictionary().Set("Type", new CosName("Metadata")), r4.Cipher(Plain, ObjectId));
        Assert.Equal(Plain, Assert.IsType<CosStream>(Open(r4, "reader").Decrypt(metadata, ObjectId)).Data.ToArray());
    }

    [Fact]
    public void Named_v2_filters_use_rc4_for_both_strings_and_streams()
    {
        var fixture = new StandardSecurityFixture(3);
        fixture.Encrypt.Set("V", new CosInteger(4))
            .Set("CF", new CosDictionary().Set("Legacy", new CosDictionary().Set("CFM", new CosName("V2"))))
            .Set("StrF", new CosName("Legacy")).Set("StmF", new CosName("Legacy"));
        var crypt = Open(fixture, "reader");
        var cipher = fixture.Cipher(Plain, ObjectId);
        Assert.Equal(Plain, Bytes(crypt.Decrypt(new CosString(cipher), ObjectId)));
        Assert.Equal(Plain, Assert.IsType<CosStream>(crypt.Decrypt(new CosStream(new CosDictionary(), cipher), ObjectId)).Data.ToArray());
    }

    [Theory]
    [InlineData(0, PdfPermissions.None)]
    [InlineData(-1, PdfPermissions.All)]
    [InlineData(4, PdfPermissions.Print)]
    [InlineData(0x12345678, PdfPermissions.Modify | PdfPermissions.Copy | PdfPermissions.Annotate | PdfPermissions.Accessibility | PdfPermissions.Assemble)]
    public void User_permissions_mask_reserved_bits_while_owner_has_all(int permissions, PdfPermissions expected)
    {
        var fixture = new StandardSecurityFixture(3, permissions: permissions);
        Assert.Equal(expected, Open(fixture, "reader").Permissions);
        Assert.Equal(PdfPermissions.All, Open(fixture, "owner").Permissions);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Legacy_object_keys_include_all_three_number_bytes_and_both_generation_bytes(int revision)
    {
        var fixture = new StandardSecurityFixture(revision);
        var crypt = Open(fixture, "reader");
        foreach (var id in new[] { new CosObjectId(1, 0), new(257, 0), new(65537, 0), new(1, 1), new(1, 257), ObjectId })
        {
            var cipher = fixture.Cipher(Plain, id);
            Assert.Equal(Plain, Bytes(crypt.Decrypt(new CosString(cipher), id)));
            if (revision < 4) Assert.Equal(cipher, Bytes(crypt.EncryptObject(new CosString(Plain), id)));
        }
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(4, false)]
    [InlineData(3, false)]
    [InlineData(5, true)]
    [InlineData(5, false)]
    public void Xref_is_clear_and_metadata_follows_its_flag_while_dictionary_strings_decrypt(int revision, bool metadata)
    {
        var fixture = new StandardSecurityFixture(revision, metadata: metadata);
        var crypt = Open(fixture, "reader");
        foreach (var type in new[] { "XRef", "Metadata", "EmbeddedFile" })
        {
            var clear = type == "XRef" || (type == "Metadata" && !metadata);
            var dictionary = new CosDictionary().Set("Type", new CosName(type))
                .Set("Label", new CosString(fixture.Cipher(Plain, ObjectId)));
            var result = Assert.IsType<CosStream>(crypt.Decrypt(new CosStream(dictionary, clear ? Plain : fixture.Cipher(Plain, ObjectId)), ObjectId));
            Assert.Equal(Plain, result.Data.ToArray());
            Assert.Equal(Plain, Bytes(result.Dictionary["Label"]!));
            var encrypted = Assert.IsType<CosStream>(crypt.EncryptObject(new CosStream(new CosDictionary().Set("Type", new CosName(type)), Plain), ObjectId));
            Assert.Equal(clear ? Plain.Length : fixture.Cipher(Plain, ObjectId).Length, encrypted.Data.Length);
            Assert.Equal(Plain, Assert.IsType<CosStream>(crypt.Decrypt(encrypted, ObjectId)).Data.ToArray());
        }
    }

    [Theory]
    [InlineData("Sig", false, true)]
    [InlineData("DocTimeStamp", false, true)]
    [InlineData("Other", true, true)]
    [InlineData("Other", false, false)]
    public void Only_signature_contents_are_exempt_from_string_encryption(string type, bool byteRange, bool signature)
    {
        var fixture = new StandardSecurityFixture(3);
        var crypt = Open(fixture, "reader");
        var cipher = fixture.Cipher(Plain, ObjectId);
        var dictionary = new CosDictionary().Set("Type", new CosName(type))
            .Set("Contents", new CosString(signature ? Plain : cipher)).Set("Reason", new CosString(cipher));
        if (byteRange) dictionary["ByteRange"] = new CosArray([new CosInteger(0)]);
        var result = Assert.IsType<CosDictionary>(crypt.Decrypt(dictionary, ObjectId));
        Assert.Equal(Plain, Bytes(result["Contents"]!));
        Assert.Equal(Plain, Bytes(result["Reason"]!));
        var encrypted = Assert.IsType<CosDictionary>(crypt.EncryptObject(result, ObjectId));
        Assert.Equal(signature ? Plain : cipher, Bytes(encrypted["Contents"]!));
        Assert.Equal(cipher, Bytes(encrypted["Reason"]!));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(31)]
    [InlineData(33)]
    public void Truncated_aes_payload_is_empty_below_iv_size_and_otherwise_preserved(int length)
    {
        var fixture = new StandardSecurityFixture(4);
        var input = Enumerable.Range(0, length).Select(i => (byte)i).ToArray();
        Assert.Equal(length < 16 ? [] : input, Bytes(Open(fixture, "reader").Decrypt(new CosString(input), ObjectId)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    public void Aes_decrypts_minimum_payload_and_accepts_legacy_missing_padding(int length)
    {
        var fixture = new StandardSecurityFixture(4);
        var plain = Enumerable.Repeat((byte)65, length).ToArray();
        Assert.Equal(plain, Bytes(Open(fixture, "reader").Decrypt(new CosString(fixture.Cipher(plain, ObjectId)), ObjectId)));
        if (length != 0)
            Assert.Equal(plain, Bytes(Open(fixture, "reader").Decrypt(new CosString(fixture.Cipher(plain, ObjectId, padded: false)), ObjectId)));
    }

    [Theory]
    [InlineData(2, "U", 31, false)]
    [InlineData(2, "U", 33, true)]
    [InlineData(2, "O", 33, true)]
    [InlineData(3, "U", 15, false)]
    [InlineData(3, "U", 16, true)]
    [InlineData(3, "U", 17, true)]
    [InlineData(3, "O", 33, true)]
    [InlineData(5, "O", 47, false)]
    [InlineData(5, "U", 47, false)]
    [InlineData(5, "O", 49, true)]
    [InlineData(5, "U", 49, true)]
    [InlineData(6, "U", 48, true)]
    public void Authentication_entries_obey_minimum_lengths_and_ignore_allowed_suffixes(int revision, string field, int length, bool accepted)
    {
        var fixture = new StandardSecurityFixture(revision);
        var original = Bytes(fixture.Encrypt[field]!);
        fixture.Encrypt[field] = new CosString(original.Concat(new byte[64]).Take(length).ToArray());
        foreach (var password in new[] { "reader", "owner" })
        {
            var crypt = CosCrypt.Open(fixture.Encrypt, fixture.Trailer, password);
            Assert.Equal(accepted, crypt is not null);
            if (crypt is not null)
            {
                Assert.Equal(password == "owner", crypt.IsOwner);
                Assert.Equal(Plain, Bytes(crypt.Decrypt(new CosString(fixture.Cipher(Plain, ObjectId)), ObjectId)));
            }
        }
    }

    [Theory]
    [InlineData("UE", "reader")]
    [InlineData("OE", "owner")]
    public void Modern_wrapped_keys_require_exactly_32_bytes(string field, string password)
    {
        foreach (var length in new[] { 0, 31, 33 })
        {
            var fixture = new StandardSecurityFixture(5);
            fixture.Encrypt[field] = new CosString(new byte[length]);
            Assert.Null(CosCrypt.Open(fixture.Encrypt, fixture.Trailer, password));
        }
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 31)]
    [InlineData(3, 0)]
    [InlineData(3, 31)]
    public void Damaged_short_owner_entries_allow_only_the_user_password(int revision, int length)
    {
        var fixture = new StandardSecurityFixture(revision, ownerEntryLength: length);
        var crypt = Open(fixture, "reader");
        Assert.False(crypt.IsOwner);
        Assert.Equal(Plain, Bytes(crypt.Decrypt(new CosString(fixture.Cipher(Plain, ObjectId)), ObjectId)));
        Assert.Null(CosCrypt.Open(fixture.Encrypt, fixture.Trailer, "owner"));
        Assert.Null(CosCrypt.Open(fixture.Encrypt, fixture.Trailer, "wrong"));
    }

    [Theory]
    [InlineData("StrF")]
    [InlineData("StmF")]
    public void Mixed_identity_and_aes256_filters_still_declare_aes256(string identityField)
    {
        var fixture = new StandardSecurityFixture(5);
        fixture.Encrypt[identityField] = new CosName("Identity");
        var crypt = Open(fixture, "reader");
        Assert.True(crypt.DeclaresAes256);
        Assert.Equal(Plain, Bytes(crypt.Decrypt(new CosString(identityField == "StrF" ? Plain : fixture.Cipher(Plain, ObjectId)), ObjectId)));
        Assert.Equal(Plain, Assert.IsType<CosStream>(crypt.Decrypt(new CosStream(new CosDictionary(), identityField == "StmF" ? Plain : fixture.Cipher(Plain, ObjectId)), ObjectId)).Data.ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Identity_and_none_filters_preserve_data_and_string_representation(bool named)
    {
        var fixture = new StandardSecurityFixture(4);
        if (named)
            Assert.IsType<CosDictionary>(Assert.IsType<CosDictionary>(fixture.Encrypt["CF"])["StdCF"])["CFM"] = new CosName("None");
        else
        {
            fixture.Encrypt["StrF"] = null;
            fixture.Encrypt["StmF"] = null;
        }
        var crypt = Open(fixture, "reader");
        Assert.False(crypt.DeclaresAes256);
        foreach (var hex in new[] { false, true })
        {
            var decrypted = Assert.IsType<CosString>(crypt.Decrypt(new CosString(Plain, hex), ObjectId));
            Assert.Equal(hex, decrypted.IsHex);
            Assert.Equal(Plain, decrypted.Bytes);
            var encrypted = Assert.IsType<CosString>(crypt.EncryptObject(new CosString(Plain, hex), ObjectId));
            Assert.True(encrypted.IsHex);
            Assert.Equal(Plain, encrypted.Bytes);
        }
    }

    [Fact]
    public void Unsupported_handlers_and_crypt_filters_throw_pdf_errors()
    {
        var fixture = new StandardSecurityFixture(4);
        fixture.Encrypt["Filter"] = new CosName("Adobe.PubSec");
        Assert.Throws<PdfException>(() => CosCrypt.Open(fixture.Encrypt, fixture.Trailer, "reader"));
        fixture.Encrypt["Filter"] = new CosName("Standard");
        fixture.Encrypt["StrF"] = new CosName("MissingFilter");
        Assert.Throws<PdfException>(() => CosCrypt.Open(fixture.Encrypt, fixture.Trailer, "reader"));
    }

    private static CosCrypt Open(StandardSecurityFixture fixture, string? password) => Assert.IsType<CosCrypt>(CosCrypt.Open(fixture.Encrypt, fixture.Trailer, password));
    private static byte[] Bytes(CosObject value) => Assert.IsType<CosString>(value).Bytes;
}
