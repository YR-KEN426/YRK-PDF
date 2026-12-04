using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class SignDialogLayoutTests
{
    [Theory]
    [InlineData(1.0, "th")]
    [InlineData(1.0, "en")]
    [InlineData(1.25, "th")]
    [InlineData(1.25, "en")]
    public void Signing_dialogs_keep_actions_and_errors_outside_the_scroll_area(double scale, string language)
    {
        Sta.Run(() =>
        {
            var workArea = new Rect(0, 0, 1366 / scale, 728 / scale);
            using var area = new SimulatedArea(workArea);
            using var app = new WpfTestApp(language);

            CheckDialog(new CreateDigitalIdDialog(), "Create", workArea);
            CheckDialog(new DigitalSignDialog(new DigitalIdStore(Array.Empty<DigitalId>()), []), "Continue", workArea);
            Assert.Empty(app.Errors);
            return true;
        });
    }

    [Theory]
    [InlineData(1.0, "th")]
    [InlineData(1.0, "en")]
    [InlineData(1.25, "th")]
    [InlineData(1.25, "en")]
    public void Wrong_password_error_is_visible_without_scrolling(double scale, string language)
    {
        Sta.Run(() =>
        {
            using var area = new SimulatedArea(new Rect(0, 0, 1366 / scale, 728 / scale));
            using var app = new WpfTestApp(language);
            var window = new DigitalSignDialog(new DigitalIdStore(Array.Empty<DigitalId>()), []);
            ShowAndLayout(window);

            typeof(DigitalSignDialog).GetMethod("ShowError", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, [ErrorCatalog.SignaturePassword, null]);
            WpfTestApp.Pump();
            window.UpdateLayout();

            var error = Assert.IsType<TextBlock>(window.FindName("ErrorText"));
            Assert.True(error.IsVisible);
            Assert.Contains("YRK-SIG-010", error.Text, StringComparison.Ordinal);
            AssertOutsideScrollViewer(error);
            Assert.InRange(Bounds(error, window).Bottom, 0, window.ActualHeight);
            var button = Assert.Single(WpfTestApp.Descendants(window).OfType<Button>(), button => button.IsDefault);
            Assert.True(Bounds(error, window).Bottom <= Bounds(button, window).Top);
            Assert.InRange(Bounds(button, window).Bottom, 0, window.ActualHeight);
            Assert.Empty(app.Errors);
            return true;
        });
    }

    [Theory]
    [InlineData(1.0, "th")]
    [InlineData(1.0, "en")]
    [InlineData(1.25, "th")]
    [InlineData(1.25, "en")]
    public void Scan_dialog_and_close_button_fit_the_work_area(double scale, string language)
    {
        Sta.Run(() =>
        {
            var workArea = new Rect(0, 0, 1366 / scale, 728 / scale);
            using var area = new SimulatedArea(workArea);
            using var app = new WpfTestApp(language);
            var window = new ScanDialog();
            ShowAndLayout(window);

            Assert.InRange(window.ActualWidth, 1, workArea.Width);
            var close = Assert.IsType<Button>(window.FindName("CloseButton"));
            Assert.True(close.IsVisible);
            var bounds = Bounds(close, window);
            Assert.InRange(bounds.Right, 0, window.ActualWidth);
            Assert.InRange(bounds.Bottom, 0, window.ActualHeight);
            Assert.Empty(app.Errors);
            return true;
        });
    }

    [Theory]
    [InlineData("CN=Somchai Jaidee", "Somchai Jaidee.cer")]
    [InlineData("CN=สมชาย ใจดี", "สมชาย ใจดี.cer")]
    [InlineData("CN=A/B:C*D?", "A B C D.cer")]
    [InlineData("CN=/:*?", "certificate.cer")]
    [InlineData("", "certificate.cer")]
    [InlineData("CN=CON", "CON_.cer")]
    [InlineData("CN=com1.test", "com1_.test.cer")]
    [InlineData("CN=Somchai   Jaidee .", "Somchai Jaidee.cer")]
    public void Certificate_export_uses_a_valid_filename_from_the_subject(string subject, string expected)
    {
        using var certificate = CreateCertificate(subject);
        var fileName = DigitalSignDialog.CertificateExportFileName(certificate);
        Assert.Equal(expected, fileName);
        Assert.Equal(-1, fileName.IndexOfAny(Path.GetInvalidFileNameChars()));
    }

    [Fact]
    public void Certificate_export_limits_the_name_before_the_extension()
    {
        using var certificate = CreateCertificate("CN=" + new string('A', 100));
        var fileName = DigitalSignDialog.CertificateExportFileName(certificate);
        Assert.Equal(new string('A', 80) + ".cer", fileName);
        Assert.Equal(-1, fileName.IndexOfAny(Path.GetInvalidFileNameChars()));
    }

    private static void CheckDialog(Window window, string action, Rect workArea)
    {
        try
        {
            ShowAndLayout(window);
            Assert.InRange(window.ActualHeight, 1, workArea.Height);
            Assert.InRange(window.ActualWidth, 1, workArea.Width);
            var visuals = WpfTestApp.Descendants(window).ToArray();
            var button = Assert.Single(visuals.OfType<Button>(), button => button.IsDefault);
            Assert.Equal(Loc.T(action), button.Content);
            AssertOutsideScrollViewer(button);
            Assert.InRange(Bounds(button, window).Bottom, 0, window.ActualHeight);
            AssertOutsideScrollViewer(Assert.IsType<TextBlock>(window.FindName("ErrorText")));
            AssertOutsideScrollViewer(Assert.IsType<Button>(window.FindName("CopyButton")));
            AssertOutsideScrollViewer(Assert.IsType<TextBlock>(window.FindName("CopyFeedback")));
            Assert.Contains(visuals.OfType<ScrollViewer>(), scroll => scroll.ViewportHeight > 0);
        }
        finally { window.Close(); }
    }

    private static void ShowAndLayout(Window window)
    {
        window.Show();
        WpfTestApp.Pump();
        typeof(UiTranslator).GetMethod("TranslateNow", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [window]);
        window.UpdateLayout();
        WpfTestApp.Pump();
    }

    private static void AssertOutsideScrollViewer(DependencyObject child)
    {
        for (var parent = VisualTreeHelper.GetParent(child); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            Assert.IsNotType<ScrollViewer>(parent, exactMatch: false);
    }

    private static Rect Bounds(FrameworkElement child, Visual ancestor) =>
        child.TransformToAncestor(ancestor).TransformBounds(new Rect(child.RenderSize));

    private static X509Certificate2 CreateCertificate(string subject)
    {
        using var key = RSA.Create(2048);
        var distinguishedName = subject.Length == 0 ? new X500DistinguishedNameBuilder().Build() : new X500DistinguishedName(subject);
        var request = new CertificateRequest(distinguishedName, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
    }

    private sealed class SimulatedArea : IDisposable
    {
        private readonly Rect? _original = WindowSizing.WorkAreaOverride;

        public SimulatedArea(Rect area) => WindowSizing.WorkAreaOverride = area;

        public void Dispose() => WindowSizing.WorkAreaOverride = _original;
    }
}
