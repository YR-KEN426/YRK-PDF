using System.Windows.Controls;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class ProtectDialogTests
{
    [Theory]
    [InlineData("en", false)]
    [InlineData("th", false)]
    [InlineData("en", true)]
    [InlineData("th", true)]
    public void Invalid_passwords_disable_protection_with_a_localized_problem(string language, bool tooLong) => Sta.Run(() =>
    {
        using var app = new WpfTestApp(language);
        var dialog = new ProtectDialog();
        try
        {
            ((CheckBox)dialog.FindName("RestrictBox")).IsChecked = true;
            var user = tooLong ? new string('\u0e01', 50) : "password";
            var owner = tooLong ? "owner" : "ｐａｓｓｗｏｒｄ";
            ((PasswordBox)dialog.FindName("OpenPassword")).Password = user;
            ((PasswordBox)dialog.FindName("OpenConfirm")).Password = user;
            ((PasswordBox)dialog.FindName("OwnerPassword")).Password = owner;
            ((PasswordBox)dialog.FindName("OwnerConfirm")).Password = owner;

            Assert.False(((Button)dialog.FindName("OkButton")).IsEnabled);
            var message = ((TextBlock)dialog.FindName("ErrorText")).Text;
            Assert.False(string.IsNullOrWhiteSpace(message));
            if (tooLong) Assert.Contains("127", message);
            else Assert.Equal(Loc.T("The owner password must be different from the password to open."), message);
            if (language == Loc.Thai) Assert.Matches("[\u0e00-\u0e7f]", message);
            Assert.Empty(app.Errors);
        }
        finally { dialog.Close(); }
        return true;
    });
}
