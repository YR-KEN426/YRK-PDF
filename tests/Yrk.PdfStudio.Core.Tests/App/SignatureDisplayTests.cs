using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf.Signatures;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class SignatureDisplayTests
{
    internal static PdfSignatureInfo Trusted(bool checkedRevocation) => new(
        "Signature1", 0, "Test signer", null, null, false, null, null, "adbe.pkcs7.detached",
        PdfSignatureStatus.Valid, true, PdfSignerIdentity.Trusted, checkedRevocation, true, false, 100, null);

    [Theory]
    [InlineData("light", "en")]
    [InlineData("dark", "en")]
    [InlineData("light", "th")]
    [InlineData("dark", "th")]
    public void Unchecked_signature_uses_warning_text_icon_and_theme_brush(string theme, string language)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(language, theme);
            var harness = new AppTestHarness();
            try
            {
                var checkedSignature = new SignatureInfoViewModel(Trusted(true));
                var uncheckedSignature = new SignatureInfoViewModel(Trusted(false));
                SetSignatures(harness.Model, checkedSignature, uncheckedSignature);
                var text = Loc.T("Valid, but revocation could not be checked");
                Assert.Equal(language == "en" ? "Valid, but revocation could not be checked"
                    : Loc.InThai("Valid, but revocation could not be checked"), text);
                Assert.Equal(text, uncheckedSignature.StatusText);
                Assert.Contains(Loc.T("Revocation could not be checked."), uncheckedSignature.Details);
                Assert.Equal(text, harness.Model.SignatureBannerText);
                Assert.Same(uncheckedSignature, harness.Model.BannerSample);
                Assert.Equal("SignatureWarningBrush", uncheckedSignature.StatusBrushKey);
                Assert.NotEqual(checkedSignature.Glyph, uncheckedSignature.Glyph);
                var icon = new TextBlock();
                ThemeResources.SetForegroundKey(icon, harness.Model.BannerSample!.StatusBrushKey);
                Assert.Same(Application.Current.Resources["SignatureWarningBrush"], icon.Foreground);
                Assert.NotEqual(((SolidColorBrush)Application.Current.Resources["SuccessBrush"]).Color,
                    ((SolidColorBrush)icon.Foreground).Color);
            }
            finally { WpfTestApp.Await(harness.DisposeAsync().AsTask()); }
            Assert.Empty(app.Errors);
            return true;
        });
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void Fully_checked_signature_retains_success_banner_and_brush(string theme)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp("en", theme);
            var harness = new AppTestHarness();
            try
            {
                var signature = new SignatureInfoViewModel(Trusted(true));
                SetSignatures(harness.Model, signature);
                Assert.Equal("Signature is valid.", signature.StatusText);
                Assert.Equal("Signed and the signature is valid.", harness.Model.SignatureBannerText);
                Assert.Equal("SuccessBrush", signature.StatusBrushKey);
                var icon = new TextBlock();
                ThemeResources.SetForegroundKey(icon, harness.Model.BannerSample!.StatusBrushKey);
                Assert.Same(Application.Current.Resources["SuccessBrush"], icon.Foreground);
                Assert.DoesNotContain(Loc.T("Revocation could not be checked."), signature.Details);
                SetSignatures(harness.Model, signature, new SignatureInfoViewModel(Trusted(true)));
                Assert.Equal("Signed and all signatures are valid.", harness.Model.SignatureBannerText);
                Assert.Equal("SuccessBrush", harness.Model.BannerSample!.StatusBrushKey);
            }
            finally { WpfTestApp.Await(harness.DisposeAsync().AsTask()); }
            Assert.Empty(app.Errors);
            return true;
        });
    }

    [Theory]
    [InlineData("en")]
    [InlineData("th")]
    public void SHA1_warning_is_localized_in_details_without_changing_valid_status(string language)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(language);
            var info = Trusted(true) with { UsesSha1 = true };
            var viewModel = new SignatureInfoViewModel(info);
            Assert.Contains(Loc.T("Old algorithm (SHA-1)"), viewModel.Details);
            Assert.DoesNotContain(Loc.T("Old algorithm (SHA-1)"), new SignatureInfoViewModel(Trusted(true)).Details);
            Assert.Equal(PdfSignatureStatus.Valid, viewModel.Info.Status);
            return true;
        });
    }

    [Fact]
    public void Derived_state_requires_valid_CA_trust_and_incomplete_revocation()
    {
        var info = Trusted(false);
        Assert.True(info.IsRevocationUnchecked);
        Assert.False((info with { RevocationChecked = true }).IsRevocationUnchecked);
        foreach (var identity in Enum.GetValues<PdfSignerIdentity>().Where(i => i != PdfSignerIdentity.Trusted))
            Assert.False((info with { Identity = identity }).IsRevocationUnchecked);
        foreach (var status in Enum.GetValues<PdfSignatureStatus>().Where(s => s != PdfSignatureStatus.Valid))
            Assert.False((info with { Status = status }).IsRevocationUnchecked);
        var userTrusted = new SignatureInfoViewModel(info with { Identity = PdfSignerIdentity.TrustedByUser });
        Assert.Equal("SuccessBrush", userTrusted.StatusBrushKey);
        Assert.Equal(Loc.T("Valid: you chose to trust this signer"), userTrusted.StatusText);
    }

    private static void SetSignatures(MainViewModel model, params SignatureInfoViewModel[] signatures) =>
        typeof(MainViewModel).GetProperty(nameof(MainViewModel.Signatures))!.SetValue(model, signatures);
}
