using System.Text;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Security;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class SecurityTests : IDisposable
{
    private static readonly string SamplePath = Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");
    private readonly PdfiumEngine _engine = new();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("yrk-security-");

    public void Dispose()
    {
        _engine.Dispose();
        _folder.Delete(recursive: true);
    }

    [Fact]
    public async Task An_open_password_is_required_and_the_owner_gets_everything()
    {
        var path = Write("protected.pdf", PdfSecurity.Protect(
            await File.ReadAllBytesAsync(SamplePath),
            new PdfProtection("เปิด123", "owner-secret", PdfPermissions.Copy | PdfPermissions.Accessibility)));

        var noPassword = await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => _engine.OpenAsync(path));
        Assert.False(noPassword.PasswordWasWrong);
        var wrong = await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => _engine.OpenAsync(path, "nope"));
        Assert.True(wrong.PasswordWasWrong);

        await using (var asUser = await _engine.OpenAsync(path, "เปิด123"))
        {
            Assert.True(asUser.IsEncrypted);
            Assert.True(asUser.Permissions.HasFlag(PdfPermissions.Copy));
            Assert.False(asUser.Permissions.HasFlag(PdfPermissions.Print));
            Assert.False(asUser.Permissions.HasFlag(PdfPermissions.Modify));
            Assert.Contains("invoice", await asUser.GetPageTextAsync(0)); // Strings and streams decrypt.
            Assert.Equal(3, asUser.PageCount);
        }

        await using var asOwner = await _engine.OpenAsync(path, "owner-secret");
        Assert.Equal(PdfPermissions.All, asOwner.Permissions);
    }

    [Fact]
    public async Task Restrictions_alone_open_without_a_password()
    {
        var path = Write("restricted.pdf", PdfSecurity.Protect(
            await File.ReadAllBytesAsync(SamplePath),
            new PdfProtection(null, "owner", PdfPermissions.Print | PdfPermissions.PrintHighQuality)));

        await using var document = await _engine.OpenAsync(path);
        Assert.True(document.IsEncrypted);
        Assert.True(document.Permissions.HasFlag(PdfPermissions.Print));
        Assert.False(document.Permissions.HasFlag(PdfPermissions.Copy));
        Assert.DoesNotContain("invoice", Encoding.Latin1.GetString(await File.ReadAllBytesAsync(path))); // Nothing readable in the file.
    }

    [Fact]
    public async Task Protection_can_be_removed_with_the_password()
    {
        var path = Write("protected.pdf", PdfSecurity.Protect(
            await File.ReadAllBytesAsync(SamplePath),
            new PdfProtection("abc", null, PdfPermissions.All)));

        byte[] plain;
        await using (var document = await _engine.OpenAsync(path, "abc"))
        {
            plain = await document.SaveDecryptedAsync();
        }

        Assert.False(PdfFiles.IsEncrypted(plain));
        await using var reopened = await _engine.OpenAsync(Write("plain.pdf", plain));
        Assert.False(reopened.IsEncrypted);
        Assert.Contains("invoice", await reopened.GetPageTextAsync(0));
    }

    [Fact]
    public void An_already_encrypted_file_is_not_encrypted_twice()
    {
        var once = PdfSecurity.Protect(File.ReadAllBytes(SamplePath), new PdfProtection("a", "b", PdfPermissions.All));
        Assert.Throws<PdfException>(() => PdfSecurity.Protect(once, new PdfProtection("c", "d", PdfPermissions.All)));
    }

    [Theory]
    [InlineData("same-password", "same-password")]
    [InlineData("password", "ｐａｓｓｗｏｒｄ")]
    [InlineData("caf\u00e9", "cafe\u0301")]
    public void Equivalent_owner_and_user_passwords_are_rejected(string user, string owner)
    {
        Assert.Equal(PdfProtectionProblems.SamePassword,
            PdfSecurity.GetProtectionProblems(new PdfProtection(user, owner, PdfPermissions.Copy)));
        Assert.Throws<PdfException>(() => PdfSecurity.Protect(File.ReadAllBytes(SamplePath),
            new PdfProtection(user, owner, PdfPermissions.Copy)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Thai_passwords_over_127_normalized_UTF8_bytes_are_rejected(bool owner)
    {
        var longPassword = new string('\u0e01', 50);
        Assert.Equal(150, Encoding.UTF8.GetByteCount(longPassword));
        var protection = owner
            ? new PdfProtection("user", longPassword, PdfPermissions.Copy)
            : new PdfProtection(longPassword, "owner", PdfPermissions.Copy);
        Assert.Equal(PdfProtectionProblems.PasswordTooLong, PdfSecurity.GetProtectionProblems(protection));
        Assert.Throws<PdfException>(() => PdfSecurity.Protect(File.ReadAllBytes(SamplePath), protection));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Thai_password_at_127_UTF8_bytes_round_trips(bool owner)
    {
        var password = new string('\u0e01', 42) + "x";
        Assert.Equal(127, Encoding.UTF8.GetByteCount(password));
        var protection = owner
            ? new PdfProtection("user", password, PdfPermissions.Copy)
            : new PdfProtection(password, "owner", PdfPermissions.Copy);
        Assert.Equal(PdfProtectionProblems.None, PdfSecurity.GetProtectionProblems(protection));
        var pdf = PdfSecurity.Protect(File.ReadAllBytes(SamplePath), protection);
        Assert.Equal(PdfUnlockResult.Unlocked, PdfSecurity.CheckPassword(pdf, password, PdfPermissions.Copy));
        Assert.Equal(owner ? PdfUnlockResult.Unlocked : PdfUnlockResult.Restricted,
            PdfSecurity.CheckPassword(pdf, password, PdfPermissions.Modify));
        Assert.Equal(PdfUnlockResult.Unlocked, PdfSecurity.CheckPassword(pdf, protection.OwnerPassword, PdfPermissions.All));
    }

    [Fact]
    public void Passwords_with_the_same_127_byte_prefix_report_both_problems()
    {
        var prefix = new string('a', 127);
        var protection = new PdfProtection(prefix + "x", prefix + "y", PdfPermissions.Copy);
        Assert.Equal(PdfProtectionProblems.SamePassword | PdfProtectionProblems.PasswordTooLong,
            PdfSecurity.GetProtectionProblems(protection));
        Assert.Throws<PdfException>(() => PdfSecurity.Protect(File.ReadAllBytes(SamplePath), protection));
    }

    [Fact]
    public void Password_length_is_checked_after_FormKC_expansion_or_contraction()
    {
        var expanded = new PdfProtection(new string('\ufb03', 43), "owner", PdfPermissions.Copy); // ffi: 129 bytes.
        Assert.Equal(PdfProtectionProblems.PasswordTooLong, PdfSecurity.GetProtectionProblems(expanded));
        Assert.Throws<PdfException>(() => PdfSecurity.Protect(File.ReadAllBytes(SamplePath), expanded));

        var contracted = new PdfProtection(new string('\uff41', 127), "owner", PdfPermissions.Copy); // Fullwidth a.
        Assert.Equal(PdfProtectionProblems.None, PdfSecurity.GetProtectionProblems(contracted));
        var pdf = PdfSecurity.Protect(File.ReadAllBytes(SamplePath), contracted);
        Assert.Equal(PdfUnlockResult.Unlocked,
            PdfSecurity.CheckPassword(pdf, new string('a', 127), PdfPermissions.Copy));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Random_owner_password_does_not_count_as_equal_to_the_empty_user_password(string? owner)
    {
        var protection = new PdfProtection(null, owner, PdfPermissions.Copy);
        Assert.Equal(PdfProtectionProblems.None, PdfSecurity.GetProtectionProblems(protection));
        var pdf = PdfSecurity.Protect(File.ReadAllBytes(SamplePath), protection);
        Assert.Equal(PdfUnlockResult.Restricted, PdfSecurity.CheckPassword(pdf, null, PdfPermissions.Modify));
    }

    [Fact]
    public async Task Core_removal_accepts_encrypted_original_bytes_and_plain_prepared_bytes()
    {
        var plain = File.ReadAllBytes(SamplePath);
        Assert.Same(plain, PdfSecurity.RemoveProtection(plain, "unused"));
        var encrypted = PdfSecurity.Protect(plain, new PdfProtection("user", "owner", PdfPermissions.Copy));
        Assert.Throws<PdfPasswordRequiredException>(() => PdfSecurity.RemoveProtection(encrypted, "wrong"));
        // Authorization belongs to the caller: the helper can decrypt prepared bytes with the open password.
        var decrypted = PdfSecurity.RemoveProtection(encrypted, "user");
        Assert.False(PdfFiles.IsEncrypted(decrypted));
        await using var document = await _engine.OpenAsync(Write("core-unprotected.pdf", decrypted));
        Assert.Contains("invoice", await document.GetPageTextAsync(0));
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
