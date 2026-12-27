using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class AboutDialogTests
{
    [Theory]
    [InlineData("en", "Open source under the Apache License 2.0")]
    [InlineData("th", "โอเพนซอร์สภายใต้สัญญาอนุญาต Apache License 2.0")]
    public void About_names_the_license_and_links_to_the_website_and_the_web_version(string language, string license) => Sta.Run(() =>
    {
        using var app = new WpfTestApp(language);
        var harness = new AppTestHarness();
        try
        {
            var dialog = new AboutDialog(new MainViewModel.AboutModel(harness.Model));
            WpfTestApp.Layout(dialog);

            Assert.Equal(new Uri("https://pdf.yrklab.com/"), Link(dialog, "WebsiteText").NavigateUri);
            var web = Link(dialog, "WebVersionText");
            Assert.Equal(new Uri(Feedback.WebVersionUrl), web.NavigateUri);
            Assert.Equal("pdfweb.yrklab.com", new TextRange(web.ContentStart, web.ContentEnd).Text);

            var texts = Texts(dialog).ToList();
            Assert.Contains(texts, text => text.Contains(license, StringComparison.Ordinal));
            Assert.Contains(texts, text => text.EndsWith("pdfweb.yrklab.com" + (language == "en" ? "." : ""), StringComparison.Ordinal));
            Assert.DoesNotContain(texts, text => text.Contains("All rights reserved", StringComparison.OrdinalIgnoreCase) || text.Contains("สงวนลิขสิทธิ์", StringComparison.Ordinal));
            dialog.Close();
            Assert.Empty(app.Errors);
        }
        finally { WpfTestApp.Await(harness.DisposeAsync().AsTask()); }
        return true;
    });

    [Fact]
    public void No_tab_of_About_is_cut_off_at_its_edge() => Sta.Run(() =>
    {
        using var app = new WpfTestApp("en");
        var harness = new AppTestHarness();
        try
        {
            var dialog = new AboutDialog(new MainViewModel.AboutModel(harness.Model))
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000, ShowActivated = false,
            };
            dialog.Show(); // Without this the tabs have no size.
            WpfTestApp.Layout(dialog);
            var tabs = Assert.IsType<TabControl>(dialog.FindName("Tabs"));
            Assert.All(tabs.Items.Cast<TabItem>(), t =>
            {
                Assert.True(t.ActualWidth > 20);
                Assert.Null(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(t)); // It would lose a side of its focus frame.
            });
            dialog.Close();
        }
        finally { WpfTestApp.Await(harness.DisposeAsync().AsTask()); }
        return true;
    });

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void About_has_four_tabs_and_opens_at_the_updates_when_asked(bool updates, int selected) => Sta.Run(() =>
    {
        using var app = new WpfTestApp("th");
        var harness = new AppTestHarness();
        try
        {
            var dialog = new AboutDialog(new MainViewModel.AboutModel(harness.Model) { OpenUpdates = updates });
            WpfTestApp.Layout(dialog);
            var tabs = Assert.IsType<TabControl>(dialog.FindName("Tabs"));
            Assert.Equal(["เกี่ยวกับ", "การอัปเดต", "ใบอนุญาต", "ข้อกฎหมาย"], tabs.Items.Cast<TabItem>().Select(t => (string)t.Header));
            Assert.Equal(selected, tabs.SelectedIndex);

            // Every license text shows in full, chosen one by one, and Copy takes the one shown.
            tabs.SelectedIndex = 2;
            var list = Assert.IsType<ComboBox>(dialog.FindName("LicenseList"));
            var text = Assert.IsType<TextBox>(dialog.FindName("NoticesText"));
            Assert.True(list.Items.Count > 10);
            string? copied = null;
            dialog.CopyText = value => copied = value;
            foreach (AboutDialog.LicenseFile file in list.Items)
            {
                list.SelectedItem = file;
                Assert.Equal(File.ReadAllText(file.Path), text.Text);
            }

            var copy = Descendants(dialog).OfType<Button>().Single(b => Equals(b.Content, "คัดลอก"));
            copy.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Equal(text.Text, copied);
            var feedback = Assert.IsType<TextBlock>(dialog.FindName("CopyFeedback"));
            Assert.Equal("คัดลอกแล้ว", feedback.Text);
            dialog.CopyText = _ => throw new System.Runtime.InteropServices.COMException();
            copy.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            string Spoken() => new System.Windows.Automation.Peers.TextBlockAutomationPeer(feedback).GetName();
            Assert.Equal(Loc.T("Could not copy. Try again."), Spoken());
            list.SelectedIndex = 0;
            Assert.Equal(string.Empty, Spoken()); // Not the result of the text before.
            dialog.Close();
            Assert.Empty(app.Errors);
        }
        finally { WpfTestApp.Await(harness.DisposeAsync().AsTask()); }
        return true;
    });

    [Fact]
    public void License_list_has_every_file_with_its_place_and_says_what_is_missing()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            foreach (var name in new[] { "LICENSE.txt", "NOTICE.txt", "licenses/b/LICENSE.txt", "licenses/a/LICENSE.txt", "licenses/z.txt" })
            {
                var path = Path.Combine(root.FullName, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "text of " + name + " ©");
            }

            var files = AboutDialog.LicenseFiles(root.FullName);
            Assert.Equal(["LICENSE.txt", "NOTICE.txt", "THIRD-PARTY-NOTICES.md", "licenses/a/LICENSE.txt", "licenses/b/LICENSE.txt", "licenses/z.txt"], files.Select(f => f.Name));
            foreach (var file in files)
                Assert.Equal(file.Name.EndsWith(".md", StringComparison.Ordinal) ? Loc.F("{0} is missing from the installation.", file.Name) : "text of " + file.Name + " ©", AboutDialog.LicenseText(file));
        }
        finally { root.Delete(recursive: true); }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent) =>
        LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>().SelectMany(child => Descendants(child).Prepend(child));

    private static Hyperlink Link(FrameworkElement dialog, string name) =>
        Assert.IsType<Hyperlink>(Assert.Single(Assert.IsType<TextBlock>(dialog.FindName(name)).Inlines));

    private static IEnumerable<string> Texts(DependencyObject parent) =>
        LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()
            .SelectMany(child => child is TextBlock block ? [block.Text] : Texts(child));
}
