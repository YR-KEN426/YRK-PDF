using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Testing;
using PdfApp = Yrk.PdfStudio.App.App;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class InlineErrorDialogTests
{
    public static IEnumerable<object[]> Cases =>
        from window in new[] { "sign", "create", "convert", "result" }
        from language in new[] { "th", "en" }
        from theme in new[] { "light", "dark" }
        select new object[] { window, language, theme };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Inline_errors_copy_redacted_reports_and_clear_controls(string kind, string language, string theme)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(language, theme);
            var folder = Directory.CreateTempSubdirectory("yrk-inline-report-");
            var previous = PdfApp.LogFolder;
            var previousArea = WindowSizing.WorkAreaOverride;
            WindowSizing.WorkAreaOverride = new Rect(0, 0, 900, 600);
            PdfApp.LogFolder = folder.FullName;
            Window? window = null;
            try
            {
                window = kind switch
                {
                    "sign" => new DigitalSignDialog(new DigitalIdStore(Array.Empty<DigitalId>()), []),
                    "create" => new CreateDigitalIdDialog(),
                    "convert" => new ConvertScanDialog([]),
                    _ => new ConvertScanResultDialog(new ConvertScanResult("", [], "text")),
                };
                var copy = (Button)window.FindName("CopyButton");
                var feedback = (TextBlock)window.FindName("CopyFeedback");
                WpfTestApp.Layout(window);
                Assert.True(window.MaxHeight <= 576);
                Assert.Equal(Visibility.Collapsed, copy.Visibility);
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(copy)));
                Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(feedback));
                Assert.Equal(Loc.T("Copy info for problem report"), AutomationProperties.GetName(copy));
                Assert.Equal(AutomationProperties.GetName(copy), copy.Content);

                var exception = new COMException(@"Cannot open C:\Users\SimulatedPrivateUser\secret.pdf for SimulatedPrivateUser");
                var error = kind switch
                {
                    "sign" => ErrorCatalog.SignatureReadIds,
                    "create" => ErrorCatalog.SignatureNameRequired,
                    "convert" => ErrorCatalog.ConvertScanAddFiles,
                    _ => ErrorCatalog.ConvertScanCopyText,
                };
                if (window is DigitalSignDialog)
                    Invoke(window, "ShowError", error, exception);
                else if (window is ConvertScanDialog)
                    Invoke(window, "AddFiles", FailingPaths(exception));
                else if (window is ConvertScanResultDialog result)
                {
                    result.CopyText = _ => throw exception;
                    ((Button)window.FindName("CopyTextButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                else
                {
                    // Validation normally has no exception; exercise the shared report state with a synthetic failure too.
                    Report(window).Show(error, exception);
                }

                Assert.Equal(Visibility.Visible, copy.Visibility);
                Assert.Contains(error.Code, ((TextBlock)window.FindName("ErrorText")).Text);
                string? copied = null;
                window.GetType().GetProperty("CopyReportText", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, (Action<string>)(text => copied = text));
                copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Contains(error.Code, copied!);
                Assert.Contains(kind == "convert" ? "Exception: ArgumentException" : "Exception: COMException", copied!);
                Assert.DoesNotContain(@"C:\Users\", copied!);
                Assert.DoesNotContain("SimulatedPrivateUser", copied!);
                Assert.DoesNotContain("secret.pdf", copied!);
                Assert.Equal(Loc.T("Copied"), feedback.Text);
                Assert.Equal(Visibility.Visible, feedback.Visibility);
                Report(window).CopyText = _ => throw new COMException("Clipboard busy");
                copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(Loc.T("Could not copy. Try again."), feedback.Text);

                if (window is DigitalSignDialog) Invoke(window, "OnIdSelectionChanged", window, new RoutedEventArgs());
                else if (window is ConvertScanDialog) Invoke(window, "Update");
                else if (window is ConvertScanResultDialog retryResult)
                {
                    retryResult.CopyText = _ => { };
                    Invoke(window, "OnCopyText", window, new RoutedEventArgs());
                }
                else Invoke(window, "OnInputChanged", window, new RoutedEventArgs());
                Assert.Equal(Visibility.Collapsed, copy.Visibility);
                Assert.Equal(Visibility.Collapsed, feedback.Visibility);
                Assert.Empty(feedback.Text);
                copied = null;
                Report(window).CopyText = text => copied = text;
                copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Null(copied);
                if (window is ConvertScanDialog)
                {
                    var file = Path.Combine(folder.FullName, "scan.png");
                    File.WriteAllBytes(file, []);
                    Invoke(window, "AddFiles", (object)new[] { file });
                    Assert.Empty(((TextBlock)window.FindName("ErrorText")).Text);
                    Assert.Equal(Visibility.Collapsed, copy.Visibility);
                }
                if (window is ConvertScanResultDialog)
                {
                    Report(window).Show(ErrorCatalog.ConvertScanOpenFolder, exception);
                    Assert.Contains(ErrorCatalog.ConvertScanOpenFolder.Code, ((TextBlock)window.FindName("ErrorText")).Text);
                    copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Contains(ErrorCatalog.ConvertScanOpenFolder.Code, copied!);
                    Assert.DoesNotContain("SimulatedPrivateUser", copied!);
                }
                Assert.Empty(app.Errors);
            }
            finally
            {
                window?.Close();
                PdfApp.LogFolder = previous;
                WindowSizing.WorkAreaOverride = previousArea;
                folder.Delete(recursive: true);
            }
            return true;
        });
    }

    [Theory]
    [InlineData("th")]
    [InlineData("en")]
    public void Create_id_validation_uses_distinct_codes_and_no_exception(string language)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(language);
            var window = new CreateDigitalIdDialog();
            try
            {
                var name = (TextBox)window.FindName("NameInput");
                var email = (TextBox)window.FindName("EmailInput");
                var password = (PasswordBox)window.FindName("PasswordInput");
                var confirm = (PasswordBox)window.FindName("ConfirmInput");
                string? copied = null;
                window.CopyReportText = text => copied = text;
                var errors = new[] { ErrorCatalog.SignatureNameRequired, ErrorCatalog.SignatureEmailInvalid,
                    ErrorCatalog.SignaturePasswordTooShort, ErrorCatalog.SignaturePasswordsMismatch };
                foreach (var error in errors)
                {
                    Invoke(window, "OnCreate", window, new RoutedEventArgs());
                    var text = ((TextBlock)window.FindName("ErrorText")).Text;
                    Assert.Contains(error.Code, text);
                    Assert.Contains(Loc.F(error.Message, 6), text);
                    Assert.False(text.Contains("{0}", StringComparison.Ordinal), text);
                    ((Button)window.FindName("CopyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Contains(error.Code, copied!);
                    Assert.DoesNotContain("Exception:", copied!.Split("\n\nRecent log:", 2)[0]); // the log tail may hold other tests' entries
                    if (error == errors[0]) { name.Text = "Test"; email.Text = "invalid"; }
                    else if (error == errors[1]) email.Text = "";
                    else if (error == errors[2]) password.Password = "123456";
                    else confirm.Password = "123456";
                    Assert.Equal(Visibility.Collapsed, ((Button)window.FindName("CopyButton")).Visibility);
                }
            }
            finally { window.Close(); }
            return true;
        });
    }

    private static InlineProblemReport Report(Window window) => (InlineProblemReport)window.GetType()
        .GetField("_problemReport", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static void Invoke(Window window, string method, params object[] args) => window.GetType()
        .GetMethods(BindingFlags.Instance | BindingFlags.NonPublic).Single(m => m.Name == method && m.GetParameters().Length == args.Length)
        .Invoke(window, args);

    private static IEnumerable<string> FailingPaths(Exception exception)
    {
        yield return "missing.pdf";
        // AddFiles catches ArgumentException; preserve the synthetic private data in the real caught exception.
        throw new ArgumentException(exception.Message, exception);
    }
}
