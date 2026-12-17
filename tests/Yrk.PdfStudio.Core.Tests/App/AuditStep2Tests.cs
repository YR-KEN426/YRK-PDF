using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class AuditStep2Tests
{
    [Theory]
    [InlineData("en", "Delete page 2?")]
    [InlineData("th", "ลบ หน้า 2 ใช่ไหม")]
    public void Delete_confirmation_has_spacing_in_both_languages(string language, string prompt)
    {
        var original = Loc.Language;
        try
        {
            Loc.Language = language;
            const string key = "Delete {0}?\n\nUndo (Ctrl+Z) brings the pages back. Nothing changes on disk until you save.";
            Assert.True(Loc.TryTranslate(key, out _));
            Assert.StartsWith(prompt + "\n\n", Loc.F(key, Loc.F("page {0}", 2)));

            using var stream = typeof(Loc).Assembly.GetManifestResourceStream($"Yrk.PdfStudio.App.Localization.{language}.json");
            Assert.NotNull(stream);
            using var dictionary = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
            Assert.DoesNotContain(dictionary.RootElement.EnumerateObject(), entry =>
                entry.Name.Contains("{0}ใช่ไหม", StringComparison.Ordinal)
                || entry.Value.GetString()!.Contains("{0}ใช่ไหม", StringComparison.Ordinal));
        }
        finally { Loc.Language = original; }
    }

    [Theory]
    [InlineData("en", "Insert")]
    [InlineData("th", "แทรก")]
    public void Shortcut_dialog_lists_every_main_menu_key(string language, string insertLabel) => Sta.Run(() =>
    {
        using var wpf = new WpfTestApp(language);
        var app = new AppTestHarness();
        try
        {
            var main = new MainWindow(app.Model, () => throw new NotSupportedException());
            var shortcuts = new ShortcutsDialog();
            WpfTestApp.Layout(shortcuts);

            var panel = Assert.IsType<StackPanel>(shortcuts.FindName("RightColumn"));
            var rows = panel.Children.OfType<Grid>()
                .ToDictionary(row => ((TextBlock)row.Children[1]).Text, row => ((TextBlock)row.Children[0]).Text);
            var actualKeys = main.InputBindings.OfType<KeyBinding>().Where(binding => binding.Modifiers == ModifierKeys.Alt)
                .Select(binding => $"Alt+{binding.Key}").Order();
            Assert.Equal(actualKeys, rows.Keys.Where(key => key.StartsWith("Alt+", StringComparison.Ordinal)).Order());
            Assert.Equal(insertLabel, rows["Alt+I"]);
            Assert.Equal(Loc.T("User guide"), rows["F1"]);
            shortcuts.Close();
            main.Close();
            return true;
        }
        finally { WpfTestApp.Await(app.DisposeAsync().AsTask()); }
    });

    [Theory]
    [InlineData("en", "Chinese, simplified", "Form field")]
    [InlineData("th", "จีนตัวย่อ", "ช่องฟอร์ม")]
    public void Affected_controls_have_readable_automation_names(string language, string chinese, string unnamedField) => Sta.Run(() =>
    {
        using var wpf = new WpfTestApp(language);
        var app = new AppTestHarness();
        try
        {
            var main = new MainWindow(app.Model, () => throw new NotSupportedException());
            var widget = new PdfFormField(0, 0, "Customer", PdfFormFieldType.Text, new(.1, .1, .5, .1), "",
                false, false, false, false, false, [], -1, 12);
            var fieldTemplate = Assert.IsType<DataTemplate>(main.Resources["TextFieldTemplate"]);
            var field = Assert.IsType<TextBox>(fieldTemplate.LoadContent());
            field.DataContext = new FormFieldViewModel(widget, 600, 800, _ => { });
            WpfTestApp.Pump();
            Assert.Equal("Customer", new TextBoxAutomationPeer(field).GetName());
            field.DataContext = new FormFieldViewModel(widget with { Name = " " }, 600, 800, _ => { });
            WpfTestApp.Pump();
            Assert.Equal(unnamedField, new TextBoxAutomationPeer(field).GetName());

            var recent = Assert.IsType<ItemsControl>(main.FindName("HomeRecentRows"));
            var recentRow = new RecentRow(new RecentFile(@"C:\private\invoice.pdf"), "");
            var recentButton = Assert.IsType<Button>(recent.ItemTemplate.LoadContent());
            recentButton.DataContext = recentRow;
            WpfTestApp.Pump();
            Assert.Equal("invoice.pdf", new ButtonAutomationPeer(recentButton).GetName());
            Assert.Equal("invoice.pdf", recentRow.ToString());
            Assert.Equal("invoice.pdf", ContainerName(recent, recentRow));

            var swatches = Assert.IsType<ItemsControl>(main.FindName("CommentSwatches"));
            string[] expected = language == "th" ? ["เหลือง", "เขียว", "น้ำเงิน", "ชมพู", "แดง", "ดำ"]
                : ["Yellow", "Green", "Blue", "Pink", "Red", "Black"];
            var names = new List<string>();
            foreach (var swatch in swatches.Items.Cast<MainViewModel.AnnotationSwatch>())
            {
                var button = Assert.IsType<Button>(swatches.ItemTemplate.LoadContent());
                button.DataContext = swatch;
                WpfTestApp.Pump();
                Assert.Equal(swatch.Color, Assert.IsType<Color>(button.CommandParameter));
                Assert.Equal(swatch.Color, Assert.IsType<SolidColorBrush>(button.Background).Color);
                names.Add(new ButtonAutomationPeer(button).GetName());
            }
            Assert.Equal(expected, names);

            foreach (var dialog in new Window[] { new OcrDialog(), new ConvertScanDialog([]) })
            {
                var list = Assert.IsType<ItemsControl>(dialog.FindName("LanguageList"));
                var choice = Assert.Single(list.Items.Cast<OcrDialog.LanguageChoice>(), item => item.Code == "chi_sim");
                var check = Assert.IsType<CheckBox>(list.ItemTemplate.LoadContent());
                check.DataContext = choice;
                WpfTestApp.Pump();
                Assert.Equal(chinese, new CheckBoxAutomationPeer(check).GetName());
                Assert.Equal(chinese, ContainerName(list, choice));
                Assert.Equal(chinese, choice.ToString());
                dialog.Close();
            }
            var feedback = new FeedbackDialog("2.0.1");
            WpfTestApp.Layout(feedback);
            foreach (var (buttonName, key) in new[] { ("FormButton", "Fill in the feedback form"), ("EmailButton", "Send an email") })
            {
                Assert.True(Loc.TryTranslate(key, out var expectedName));
                var button = Assert.IsType<Button>(feedback.FindName(buttonName));
                Assert.Equal(expectedName, new ButtonAutomationPeer(button).GetName());
            }

            feedback.Close();
            main.Close();
            return true;
        }
        finally { WpfTestApp.Await(app.DisposeAsync().AsTask()); }
    });

    private static string ContainerName(ItemsControl control, object item)
    {
        var container = new ContentPresenter { Style = control.ItemContainerStyle, DataContext = item };
        WpfTestApp.Pump();
        return AutomationProperties.GetName(container);
    }
}
