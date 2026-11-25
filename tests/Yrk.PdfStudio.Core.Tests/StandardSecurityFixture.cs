using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Yrk.PdfStudio.Core.Pdf.Cos;

namespace Yrk.PdfStudio.Core.Tests;

// Synthetic ISO 32000 standard-handler vectors. No production security code is used to
// derive keys, authenticate passwords, or encrypt payloads (including RC4 and R6 hashing).
internal sealed class StandardSecurityFixture
{
    private static readonly byte[] Padding = Convert.FromHexString("28BF4E5E4E758A4164004E56FFFA01082E2E00B6D0683E802F0CA9FE6453697A");
    private readonly byte[] _key;
    private readonly int _revision;
    public CosDictionary Encrypt { get; }
    public CosDictionary Trailer { get; }

    public StandardSecurityFixture(int revision, string user = "reader", string owner = "owner", int keyBytes = 16,
        int permissions = -17, bool metadata = true, bool utf8 = false, int? declaredLength = null, int ownerEntryLength = 32)
    {
        _revision = revision;
        var id = Convert.FromHexString("00112233445566778899AABBCCDDEEFF");
        Trailer = new CosDictionary().Set("ID", new CosArray([new CosString(id), new CosString(id)]));
        Encrypt = new CosDictionary().Set("Filter", new CosName("Standard"))
            .Set("V", new CosInteger(revision == 2 ? 1 : revision == 3 ? 2 : revision == 4 ? 4 : 5))
            .Set("R", new CosInteger(revision)).Set("P", new CosInteger(permissions))
            .Set("Length", new CosInteger(declaredLength ?? (revision >= 5 ? 256 : keyBytes * 8)))
            .Set("EncryptMetadata", new CosBoolean(metadata));
        if (revision >= 4)
        {
            Encrypt.Set("CF", new CosDictionary().Set("StdCF", new CosDictionary()
                .Set("CFM", new CosName(revision == 4 ? "AESV2" : "AESV3"))
                .Set("AuthEvent", new CosName("DocOpen")).Set("Length", new CosInteger(revision == 4 ? 16 : 32))))
                .Set("StrF", new CosName("StdCF")).Set("StmF", new CosName("StdCF"));
        }

        if (revision >= 5)
        {
            _key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
            var userBytes = ModernPassword(user);
            var ownerBytes = ModernPassword(owner);
            byte[] uv = [1, 3, 5, 7, 9, 11, 13, 15], uk = [2, 4, 6, 8, 10, 12, 14, 16];
            byte[] ov = [21, 23, 25, 27, 29, 31, 33, 35], ok = [22, 24, 26, 28, 30, 32, 34, 36];
            byte[] u = [.. PasswordHash(userBytes, uv, []), .. uv, .. uk];
            Encrypt.Set("U", new CosString(u)).Set("O", new CosString([.. PasswordHash(ownerBytes, ov, u), .. ov, .. ok]))
                .Set("UE", new CosString(AesCbc(PasswordHash(userBytes, uk, []), _key, new byte[16], PaddingMode.None)))
                .Set("OE", new CosString(AesCbc(PasswordHash(ownerBytes, ok, u), _key, new byte[16], PaddingMode.None)));
            var perms = new byte[16];
            BinaryPrimitives.WriteInt32LittleEndian(perms, permissions);
            perms.AsSpan(4, 4).Fill(255);
            perms[8] = (byte)(metadata ? 'T' : 'F');
            "adb"u8.CopyTo(perms.AsSpan(9));
            using var aes = Aes.Create();
            aes.Key = _key;
            Encrypt.Set("Perms", new CosString(aes.EncryptEcb(perms, PaddingMode.None)));
            return;
        }

        var size = revision == 2 ? 5 : keyBytes;
        var encoding = utf8 ? Encoding.UTF8 : Encoding.Latin1;
        var paddedUser = Pad(encoding.GetBytes(user));
        var ownerHash = MD5.HashData(Pad(encoding.GetBytes(owner)));
        if (revision >= 3)
            for (var i = 0; i < 50; i++) ownerHash = MD5.HashData(ownerHash);
        var ownerKey = ownerHash[..size];
        var o = Rc4(ownerKey, paddedUser);
        if (revision >= 3)
            for (var i = 1; i < 20; i++) o = Rc4(Xor(ownerKey, i), o);
        // Damaged legacy owner entries may still authenticate through the user password.
        o = o.Take(ownerEntryLength).ToArray();
        var permissionBytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(permissionBytes, permissions);
        byte[] material = [.. paddedUser, .. o, .. permissionBytes, .. id];
        if (revision >= 4 && !metadata) material = [.. material, 255, 255, 255, 255];
        var hash = MD5.HashData(material);
        if (revision >= 3)
            for (var i = 0; i < 50; i++) hash = MD5.HashData(hash[..size]);
        _key = hash[..size];
        var uLegacy = revision == 2 ? Rc4(_key, Padding) : Rc4(_key, MD5.HashData([.. Padding, .. id]));
        if (revision >= 3)
        {
            for (var i = 1; i < 20; i++) uLegacy = Rc4(Xor(_key, i), uLegacy);
            uLegacy = [.. uLegacy, .. new byte[16]];
        }
        Encrypt.Set("O", new CosString(o)).Set("U", new CosString(uLegacy));
    }

    // CosWriter only serializes objects: every encrypted byte is prepared by this fixture.
    public byte[] CreatePdf()
    {
        using var output = new MemoryStream();
        var writer = new CosWriter(output);
        writer.WriteRaw("%PDF-1.7\n");
        CosObject[] objects =
        [
            new CosDictionary().Set("Type", new CosName("Catalog")).Set("Pages", new CosReference(2, 0)),
            new CosDictionary().Set("Type", new CosName("Pages")).Set("Count", new CosInteger(1))
                .Set("Kids", new CosArray([new CosReference(3, 0)])),
            new CosDictionary().Set("Type", new CosName("Page")).Set("Parent", new CosReference(2, 0))
                .Set("MediaBox", CosArray.FromNumbers(0, 0, 100, 100)).Set("Resources", new CosDictionary())
                .Set("Contents", new CosReference(4, 0)),
            new CosStream(new CosDictionary(), Cipher("q 0 0 10 10 re f Q"u8.ToArray(), new CosObjectId(4, 0))),
            Encrypt,
            new CosDictionary().Set("Title", new CosString(Cipher("fixture title"u8.ToArray(), new CosObjectId(6, 0)), true)),
        ];
        var offsets = new List<long>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(writer.Position);
            writer.WriteIndirectObject(new CosObjectId(i + 1, 0), objects[i]);
        }
        var xref = writer.Position;
        writer.WriteRaw("xref\n0 7\n0000000000 65535 f \n");
        foreach (var offset in offsets) writer.WriteRaw(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        writer.WriteRaw("trailer\n");
        writer.Write(Trailer.Clone().Set("Size", new CosInteger(7)).Set("Root", new CosReference(1, 0))
            .Set("Encrypt", new CosReference(5, 0)).Set("Info", new CosReference(6, 0)));
        writer.WriteRaw("\nstartxref\n" + xref.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n");
        return output.ToArray();
    }

    public byte[] Cipher(byte[] plain, CosObjectId id, bool padded = true)
    {
        var key = _key;
        if (_revision < 5)
        {
            var objectBytes = new byte[5];
            var number = BitConverter.GetBytes(id.Number);
            var generation = BitConverter.GetBytes(id.Generation);
            number.AsSpan(0, 3).CopyTo(objectBytes);
            generation.AsSpan(0, 2).CopyTo(objectBytes.AsSpan(3));
            byte[] material = [.. key, .. objectBytes];
            if (_revision == 4) material = [.. material, .. "sAlT"u8.ToArray()];
            key = MD5.HashData(material)[..Math.Min(key.Length + 5, 16)];
        }
        if (_revision < 4) return Rc4(key, plain);
        byte[] iv = [16, 15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1];
        return [.. iv, .. AesCbc(key, plain, iv, padded ? PaddingMode.PKCS7 : PaddingMode.None)];
    }

    private byte[] PasswordHash(byte[] password, byte[] salt, byte[] user)
    {
        var hash = SHA256.HashData([.. password, .. salt, .. user]);
        if (_revision == 5) return hash;
        var rounds = 0;
        byte last;
        do
        {
            byte[] block = [.. password, .. hash, .. user];
            var repeated = new byte[block.Length * 64];
            for (var i = 0; i < 64; i++) block.CopyTo(repeated, i * block.Length);
            var encrypted = AesCbc(hash[..16], repeated, hash[16..32], PaddingMode.None);
            var selector = encrypted.Take(16).Sum(b => b) % 3;
            hash = selector == 0 ? SHA256.HashData(encrypted) : selector == 1 ? SHA384.HashData(encrypted) : SHA512.HashData(encrypted);
            last = encrypted[^1];
            rounds++;
        } while (rounds < 64 || last > rounds - 32);
        return hash[..32];
    }

    private static byte[] ModernPassword(string value) => Encoding.UTF8.GetBytes(value.Normalize(NormalizationForm.FormKC)).Take(127).ToArray();
    private static byte[] Pad(byte[] value) => value.Concat(Padding).Take(32).ToArray();
    private static byte[] Xor(byte[] key, int value) => key.Select(b => (byte)(b ^ value)).ToArray();
    private static byte[] AesCbc(byte[] key, byte[] plain, byte[] iv, PaddingMode padding)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.EncryptCbc(plain, iv, padding);
    }

    private static byte[] Rc4(byte[] key, byte[] input)
    {
        var state = Enumerable.Range(0, 256).ToArray();
        var j = 0;
        for (var i = 0; i < 256; i++)
        {
            j = (j + state[i] + key[i % key.Length]) % 256;
            (state[i], state[j]) = (state[j], state[i]);
        }
        var x = 0;
        j = 0;
        return input.Select(b =>
        {
            x = (x + 1) % 256;
            j = (j + state[x]) % 256;
            (state[x], state[j]) = (state[j], state[x]);
            return (byte)(b ^ state[(state[x] + state[j]) % 256]);
        }).ToArray();
    }
}
