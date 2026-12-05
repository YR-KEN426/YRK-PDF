using System.Security.Cryptography;
using System.Text;
using Yrk.PdfStudio.Core.Pdf.Cos;

namespace Yrk.PdfStudio.Core.Pdf.Security;

/// <summary>What a reader may do without the owner password (ISO 32000-2, table 22).</summary>
[Flags]
public enum PdfPermissions : uint
{
    None = 0,
    Print = 1 << 2,
    Modify = 1 << 3,
    Copy = 1 << 4,
    Annotate = 1 << 5,
    FillForms = 1 << 8,
    Accessibility = 1 << 9,
    Assemble = 1 << 10,
    PrintHighQuality = 1 << 11,
    All = Print | Modify | Copy | Annotate | FillForms | Accessibility | Assemble | PrintHighQuality,
}

/// <param name="UserPassword">Needed to open the file; null or empty opens without a password.</param>
/// <param name="OwnerPassword">Needed to change the restrictions; null makes a random one (nobody can lift them).</param>
/// <param name="Allowed">What anyone who can open the file may do.</param>
public sealed record PdfProtection(string? UserPassword, string? OwnerPassword, PdfPermissions Allowed);

[Flags]
public enum PdfProtectionProblems
{
    None = 0,
    SamePassword = 1,
    PasswordTooLong = 2,
}

/// <summary>
/// Password protection with AES-256 (standard security handler, revision 6, as in PDF 2.0 and Acrobat X
/// and later). The file is rewritten as one clean revision; every string and stream is encrypted with
/// a random file key, which the passwords unlock.
/// </summary>
public static class PdfSecurity
{
    private const int KeyLength = 32;
    public const int MaxPasswordBytes = 127;

    /// <summary>Checks passwords using the same FormKC normalization and UTF-8 truncation as encryption.</summary>
    public static PdfProtectionProblems GetProtectionProblems(PdfProtection protection)
    {
        ArgumentNullException.ThrowIfNull(protection);
        var user = Password(protection.UserPassword, truncate: false);
        var owner = Password(protection.OwnerPassword, truncate: false);
        var problems = user.Length > MaxPasswordBytes || owner.Length > MaxPasswordBytes
            ? PdfProtectionProblems.PasswordTooLong : PdfProtectionProblems.None;
        // An absent owner password is replaced by a random secret, not by the empty password.
        if (!string.IsNullOrEmpty(protection.OwnerPassword)
            && user.AsSpan(0, Math.Min(user.Length, MaxPasswordBytes))
                .SequenceEqual(owner.AsSpan(0, Math.Min(owner.Length, MaxPasswordBytes))))
        {
            problems |= PdfProtectionProblems.SamePassword;
        }

        return problems;
    }

    /// <summary>Encrypts an unencrypted PDF.</summary>
    /// <exception cref="PdfException">The passwords are invalid, or the PDF is already encrypted or cannot be read.</exception>
    public static byte[] Protect(byte[] pdf, PdfProtection protection)
    {
        var problems = GetProtectionProblems(protection);
        if (problems.HasFlag(PdfProtectionProblems.PasswordTooLong))
        {
            throw new PdfException("Passwords must not exceed 127 UTF-8 bytes after normalization.");
        }

        if (problems.HasFlag(PdfProtectionProblems.SamePassword))
        {
            throw new PdfException("The owner password must be different from the password to open.");
        }

        var document = CosDocument.Load(pdf);
        if (document.IsEncrypted)
        {
            throw new PdfException("Remove the existing protection first.");
        }

        var fileKey = RandomNumberGenerator.GetBytes(KeyLength);
        var user = Password(protection.UserPassword);
        var owner = string.IsNullOrEmpty(protection.OwnerPassword)
            ? RandomNumberGenerator.GetBytes(32)
            : Password(protection.OwnerPassword);

        // U and UE: the user password checks itself and unlocks the file key.
        var userValidationSalt = RandomNumberGenerator.GetBytes(8);
        var userKeySalt = RandomNumberGenerator.GetBytes(8);
        byte[] u = [.. Hash(user, userValidationSalt, []), .. userValidationSalt, .. userKeySalt];
        var ue = AesNoPadding(Hash(user, userKeySalt, []), fileKey);

        // O and OE: the same for the owner password, bound to U.
        var ownerValidationSalt = RandomNumberGenerator.GetBytes(8);
        var ownerKeySalt = RandomNumberGenerator.GetBytes(8);
        byte[] o = [.. Hash(owner, ownerValidationSalt, u), .. ownerValidationSalt, .. ownerKeySalt];
        var oe = AesNoPadding(Hash(owner, ownerKeySalt, u), fileKey);

        // Unused bits 7, 8 and 13–32 must be set; bits 1–2 must be clear.
        var p = unchecked((int)(0xFFFFF0C0u | (uint)protection.Allowed));
        var perms = new byte[16];
        BitConverter.GetBytes(p).CopyTo(perms, 0);
        perms[4] = perms[5] = perms[6] = perms[7] = 0xFF;
        perms[8] = (byte)'T'; // Metadata is encrypted too.
        perms[9] = (byte)'a';
        perms[10] = (byte)'d';
        perms[11] = (byte)'b';
        RandomNumberGenerator.Fill(perms.AsSpan(12));
        using (var aes = Aes.Create())
        {
            aes.Key = fileKey;
            perms = aes.EncryptEcb(perms, PaddingMode.None);
        }

        var cryptFilter = new CosDictionary()
            .Set("Type", new CosName("CryptFilter"))
            .Set("CFM", new CosName("AESV3"))
            .Set("AuthEvent", new CosName("DocOpen"))
            .Set("Length", new CosInteger(32));
        var encrypt = new CosDictionary()
            .Set("Filter", new CosName("Standard"))
            .Set("V", new CosInteger(5))
            .Set("R", new CosInteger(6))
            .Set("Length", new CosInteger(256))
            .Set("CF", new CosDictionary().Set("StdCF", cryptFilter))
            .Set("StmF", new CosName("StdCF"))
            .Set("StrF", new CosName("StdCF"))
            .Set("O", new CosString(o, isHex: true))
            .Set("U", new CosString(u, isHex: true))
            .Set("OE", new CosString(oe, isHex: true))
            .Set("UE", new CosString(ue, isHex: true))
            .Set("Perms", new CosString(perms, isHex: true))
            .Set("P", new CosInteger(p))
            .Set("EncryptMetadata", new CosBoolean(true));
        return CosCompactWriter.Write(document, new CosEncryption(fileKey, encrypt));
    }

    /// <summary>Whether <paramref name="password"/> opens the file and allows <paramref name="needed"/>.</summary>
    public static PdfUnlockResult CheckPassword(byte[] pdf, string? password, PdfPermissions needed)
    {
        try
        {
            Open(pdf, password, needed);
            return PdfUnlockResult.Unlocked;
        }
        catch (PdfPasswordRequiredException)
        {
            return PdfUnlockResult.WrongPassword;
        }
        catch (PdfRestrictedException)
        {
            return PdfUnlockResult.Restricted;
        }
    }

    /// <summary>
    /// The file without its encryption, as one clean revision, for a step that rewrites the whole file;
    /// <see cref="Relock"/> then puts the same protection back.
    /// </summary>
    /// <exception cref="PdfPasswordRequiredException">The password is wrong.</exception>
    /// <exception cref="PdfRestrictedException">The password is the user password and the restrictions forbid <paramref name="needed"/>.</exception>
    public static byte[] Unlock(byte[] pdf, string? password, PdfPermissions needed) =>
        CosCompactWriter.Write(Open(pdf, password, needed), decrypt: true);

    /// <summary>
    /// Removes encryption from the supplied bytes, including incremental edits prepared after a native save.
    /// Unencrypted bytes are returned unchanged. The caller is responsible for authorizing security changes.
    /// </summary>
    public static byte[] RemoveProtection(byte[] pdf, string? password) =>
        PdfFiles.IsEncrypted(pdf) ? Unlock(pdf, password, PdfPermissions.None) : pdf;

    /// <summary>
    /// Encrypts <paramref name="plain"/> exactly as <paramref name="original"/> was: same file key, passwords,
    /// restrictions and method (RC4, AES-128 or AES-256).
    /// </summary>
    public static byte[] Relock(byte[] plain, byte[] original, string? password)
    {
        var source = CosDocument.Load(original, password ?? string.Empty);
        var document = CosDocument.Load(plain);
        if (source.Crypt is not { } crypt || document.IsEncrypted)
        {
            throw new PdfException("The protection could not be put back.");
        }

        // RC4 and AES-128 keys depend on the first file identifier, so it must stay the same.
        if (source.Trailer["ID"] is CosArray id)
        {
            document.Trailer["ID"] = id;
        }

        return CosCompactWriter.Write(document, crypt);
    }

    /// <summary>Opens an encrypted (or plain) file for changes made as incremental updates, encrypted with its own key.</summary>
    internal static CosDocument Open(byte[] pdf, string? password, PdfPermissions needed, bool rejectCustomStreamEncryption = false)
    {
        var document = CosDocument.Load(pdf, password ?? string.Empty, rejectCustomStreamEncryption);
        if (needed != PdfPermissions.None && document.Crypt is { IsOwner: false } crypt && (crypt.Permissions & needed) == 0)
        {
            throw new PdfRestrictedException();
        }

        return document;
    }

    /// <summary>FormKC UTF-8 bytes, optionally truncated to 127 bytes (§7.6.4.3.3; SASLprep is not applied).</summary>
    private static byte[] Password(string? password, bool truncate = true)
    {
        var bytes = Encoding.UTF8.GetBytes((password ?? string.Empty).Normalize(NormalizationForm.FormKC));
        return truncate && bytes.Length > MaxPasswordBytes ? bytes[..MaxPasswordBytes] : bytes;
    }

    /// <summary>Algorithm 2.B: the hardened SHA-2 hash of revision 6.</summary>
    internal static byte[] Hash(byte[] password, byte[] salt, byte[] userKey)
    {
        var k = SHA256.HashData([.. password, .. salt, .. userKey]);
        using var aes = Aes.Create();
        for (var round = 0; ; round++)
        {
            var k1 = new byte[64 * (password.Length + k.Length + userKey.Length)];
            var block = k1.AsSpan();
            for (var i = 0; i < 64; i++)
            {
                password.CopyTo(block);
                k.AsSpan().CopyTo(block[password.Length..]);
                userKey.CopyTo(block[(password.Length + k.Length)..]);
                block = block[(password.Length + k.Length + userKey.Length)..];
            }

            aes.Key = k[..16];
            var e = aes.EncryptCbc(k1, k.AsSpan(16, 16), PaddingMode.None);
            var sum = 0;
            for (var i = 0; i < 16; i++)
            {
                sum += e[i];
            }

            k = (sum % 3) switch
            {
                0 => SHA256.HashData(e),
                1 => SHA384.HashData(e),
                _ => SHA512.HashData(e),
            };

            if (round >= 63 && e[^1] <= round + 1 - 32)
            {
                return k[..32];
            }
        }
    }

    private static byte[] AesNoPadding(byte[] key, byte[] data)
    {
        using var aes = Aes.Create();
        aes.Key = key[..32];
        return aes.EncryptCbc(data, new byte[16], PaddingMode.None);
    }
}

/// <summary>Encrypts strings and streams for the writers (AESV3: random IV in front, PKCS#7 padding).</summary>
internal class CosEncryption(byte[] fileKey, CosDictionary encryptDictionary)
{
    public CosDictionary Dictionary { get; } = encryptDictionary;

    /// <summary>The catalog must declare Adobe extension level 8 (AES-256 in a 1.7 file).</summary>
    public virtual bool DeclaresAes256 => true;

    /// <summary>Encrypts the strings and stream data inside object <paramref name="id"/> (references and names stay as they are).</summary>
    public virtual CosObject EncryptObject(CosObject value, CosObjectId id) => value switch
    {
        CosString s => new CosString(Encrypt(s.Bytes), isHex: true),
        CosArray array => new CosArray(array.Items.Select(i => EncryptObject(i, id))),
        CosStream stream => new CosStream((CosDictionary)EncryptObject(stream.Dictionary, id), Encrypt(stream.Data.Span)),
        CosDictionary dictionary => EncryptEntries(dictionary, id),
        _ => value,
    };

    private CosDictionary EncryptEntries(CosDictionary dictionary, CosObjectId id)
    {
        // Signature contents are excluded from encryption, as in CosCrypt.Transform.
        var isSignature = (dictionary["Type"] as CosName)?.Value is "Sig" or "DocTimeStamp" || dictionary["ByteRange"] is not null;
        var copy = new CosDictionary { HasDuplicateKeys = dictionary.HasDuplicateKeys };
        foreach (var (key, value) in dictionary.Entries)
        {
            copy[key] = isSignature && key == "Contents" ? value : EncryptObject(value, id);
        }

        return copy;
    }

    private byte[] Encrypt(ReadOnlySpan<byte> data)
    {
        using var aes = Aes.Create();
        aes.Key = fileKey;
        var iv = RandomNumberGenerator.GetBytes(16);
        return [.. iv, .. aes.EncryptCbc(data, iv, PaddingMode.PKCS7)];
    }
}

public enum PdfUnlockResult
{
    Unlocked,
    WrongPassword,

    /// <summary>The user password is right, but the owner password is needed for the change.</summary>
    Restricted,
}
