using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Security;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppSecurityTests
{
    [Theory]
    [InlineData("RC4", false)]
    [InlineData("AES-128", false)]
    [InlineData("AES-256", false)]
    [InlineData("RC4", true)]
    [InlineData("AES-128", true)]
    [InlineData("AES-256", true)]
    public async Task Changing_protection_preserves_unsaved_placed_text(string encryption, bool protect)
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var plain = File.ReadAllBytes(source);
        var encrypted = encryption switch
        {
            "RC4" => ProtectedPdfFactory.Legacy(plain, 3, "V2", "user", "owner"),
            "AES-128" => ProtectedPdfFactory.Legacy(plain, 4, "AESV2", "user", "owner"),
            "AES-256" => PdfSecurity.Protect(plain, new PdfProtection("user", "owner", PdfPermissions.All)),
            _ => throw new ArgumentOutOfRangeException(nameof(encryption)),
        };
        File.WriteAllBytes(source, encrypted);
        app.Dialogs.Answer("PromptPassword", "user");
        Assert.True(await app.OpenAsync(source));
        app.Dialogs.Answer("ConfirmPassword", "user");
        app.Model.AddTextCommand.Execute(null);
        app.Model.OnPageClicked(app.Model.Pages[0], .2, .6);
        const string text = "UNSAVED-SECURITY-EDIT";
        app.Model.CommitText(Assert.Single(app.Model.Pages[0].Items), text);
        Assert.True(app.Model.IsDirty);
        // Placed text has not reached the native document or the source file yet.
        Assert.DoesNotContain(text, await AppTextEditTests.Document(app).GetPageTextAsync(0));
        var target = app.PathFor("changed-security.pdf");
        app.Dialogs.Answer("AskOwnerPassword", "owner"); // Legacy fixtures restrict copying.
        app.Dialogs.Answer("PickSavePdfFile", target);
        if (protect)
        {
            app.Dialogs.Answer("AskProtection", new PdfProtection("new-user", "new-owner", PdfPermissions.Copy));
            await app.Model.ProtectCommand.ExecuteAsync(null);
        }
        else
        {
            await app.Model.RemoveProtectionCommand.ExecuteAsync(null);
        }

        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.False(app.Model.IsDirty);
        Assert.Equal(encrypted, File.ReadAllBytes(source));
        Assert.Equal(protect, PdfFiles.IsEncrypted(File.ReadAllBytes(target)));
        await using var output = await app.Engine.OpenAsync(target, protect ? "new-user" : null);
        Assert.Contains(text, await output.GetPageTextAsync(0));
        Assert.Contains(text, await AppTextEditTests.Document(app).GetPageTextAsync(0));
        if (protect)
        {
            Assert.Equal(PdfPermissions.All, AppTextEditTests.Document(app).Permissions);
            Assert.Equal(PdfUnlockResult.WrongPassword,
                PdfSecurity.CheckPassword(File.ReadAllBytes(target), "user", PdfPermissions.None));
        }
    }
}
