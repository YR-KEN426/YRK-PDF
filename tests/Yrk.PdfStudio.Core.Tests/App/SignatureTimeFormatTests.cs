using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class SignatureTimeFormatTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("th")]
    public void Signing_time_uses_the_apps_date_style_without_the_raw_pdf_offset(string language)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(language);
            var time = new DateTimeOffset(2026, 12, 3, 8, 15, 30, TimeSpan.FromHours(7));
            var text = SignatureInfoViewModel.FormatSigningTime(time);
            Assert.DoesNotContain("+07'00'", text, StringComparison.Ordinal);
            Assert.DoesNotContain("'", text, StringComparison.Ordinal);
            Assert.DoesNotContain("2026.12", text, StringComparison.Ordinal);
            Assert.Equal(time.ToLocalTime().ToString("g", Loc.FormatCulture), text);
            return true;
        });
    }
}
