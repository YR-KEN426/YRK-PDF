using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Yrk.PdfStudio.Core.Security;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class UpdateSignatureMutationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Content_digest_uses_normalized_ordinal_ascending_names_and_exact_framing(bool reverseArchiveOrder)
    {
        var folder = Directory.CreateTempSubdirectory("yrk-digest-vector-");
        try
        {
            var path = Path.Combine(folder.FullName, "package.zip");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                (string, byte[])[] entries =
                {
                    ("lib/z.dll", "last"u8.ToArray()), ("lib\\A.dll", [0, 1, 255]),
                    ("lib/a.dll", []), ("metadata", "excluded"u8.ToArray()), ("lib/empty/", []),
                };
                if (reverseArchiveOrder) Array.Reverse(entries);
                foreach (var (name, bytes) in entries)
                {
                    using var stream = zip.CreateEntry(name).Open();
                    stream.Write(bytes);
                }
            }
            // Oracle specifies the complete signed byte sequence, independently of zip iteration/sorting.
            var statement = "lib/A.dll\n" + Convert.ToHexStringLower(SHA256.HashData(new byte[] { 0, 1, 255 })) + "\n"
                + "lib/a.dll\n" + Convert.ToHexStringLower(SHA256.HashData(Array.Empty<byte>())) + "\n"
                + "lib/z.dll\n" + Convert.ToHexStringLower(SHA256.HashData("last"u8)) + "\n";
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(statement))), UpdateSignature.ContentDigest(path));
        }
        finally { folder.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("metadata")]
    [InlineData("lib/directory/")]
    [InlineData("Lib/app.dll")]
    public void Packages_without_program_files_are_rejected(string entry)
    {
        var folder = Directory.CreateTempSubdirectory("yrk-empty-package-");
        try
        {
            var path = Path.Combine(folder.FullName, "package.zip");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) zip.CreateEntry(entry);
            Assert.Throws<InvalidDataException>(() => UpdateSignature.ContentDigest(path));
        }
        finally { folder.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_valid_signature_from_a_non_p256_key_is_rejected(bool content)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var signature = content ? UpdateSignature.SignContent(key, "app", "1", "abcd") : UpdateSignature.Sign(key, "app", "1", "app.zip", "abcd");
        var pem = key.ExportSubjectPublicKeyInfoPem();
        Assert.False(content ? UpdateSignature.VerifyContent(pem, "app", "1", "abcd", signature) : UpdateSignature.Verify(pem, "app", "1", "app.zip", "abcd", signature));
    }
}
