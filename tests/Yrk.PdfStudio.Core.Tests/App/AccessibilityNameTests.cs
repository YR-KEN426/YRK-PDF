using System.Reflection;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Xml.Linq;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf.ETax;
using Yrk.PdfStudio.Core.Pdf.Scan;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class AccessibilityNameTests
{
    [Theory]
    [InlineData("en", "Page 3")]
    [InlineData("th", "หน้า 3")]
    public void Item_names_use_labels_without_storage_paths(string language, string pageLabel)
    {
        var oldLanguage = Loc.Language;
        try
        {
            Loc.Language = language;
            const string privatePath = @"C:\Users\PrivateWindowsUser\AppData\Local\file.pfx";
            var id = new DigitalId("Example signer", null, null, null, privatePath);
            Assert.Equal("Example signer", id.AccessibilityName);
            Assert.Equal(id.AccessibilityName, id.ToString());
            Assert.Equal(Loc.T("Digital ID"), (id with { Name = privatePath }).AccessibilityName);
            Assert.Equal(Loc.T("Digital ID"), (id with { Name = " " }).AccessibilityName);

            var area = ThaiAreas.Provinces.First(a => a.Code == "10");
            Assert.Equal("10 กรุงเทพมหานคร", area.AccessibilityName);

            var page = new ScanPageEntry(new ScanSessionPage(privatePath, new ScannedPage(new(1, 1, 4, new byte[4]), 72, 72)));
            var changed = new List<string?>();
            page.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            page.Number = 3;
            Assert.Equal(pageLabel, page.PageLabel);
            Assert.Contains(nameof(ScanPageEntry.PageLabel), changed);

            // Thumbnails that are not realized yet are read through ToString (B-031).
            var thumbnail = new PageViewModel(2, new Core.Pdf.PdfPageSize(595, 842));
            Assert.Equal(pageLabel, thumbnail.AccessibilityName);
            Assert.Equal(pageLabel, thumbnail.ToString());
        }
        finally { Loc.Language = oldLanguage; }
    }

    [Fact]
    public void RefreshAccessibilityName_notifies_bindings_with_the_current_language()
    {
        var oldLanguage = Loc.Language;
        try
        {
            Loc.Language = Loc.English;
            var page = new PageViewModel(2, new Core.Pdf.PdfPageSize(595, 842));
            Assert.Equal("Page 3", page.AccessibilityName);
            var names = new List<string>();
            page.PropertyChanged += (_, e) =>
            {
                Assert.Equal(nameof(PageViewModel.AccessibilityName), e.PropertyName);
                names.Add(page.AccessibilityName);
            };

            Loc.Language = Loc.Thai;
            page.RefreshAccessibilityName();
            Loc.Language = Loc.English;
            page.RefreshAccessibilityName();

            Assert.Equal(new[] { "หน้า 3", "Page 3" }, names);
        }
        finally { Loc.Language = oldLanguage; }
    }

    [Fact]
    public void Menu_peer_names_follow_the_translated_header() => Sta.Run(() =>
    {
        using var app = new WpfTestApp(Loc.English);
        var open = new MenuItem { Header = "Open…", Command = ApplicationCommands.Open };
        var recent = new MenuItem { Header = "Recent files", Items = { new MenuItem { Header = "Remove from list" } } };
        var copy = new MenuItem { Header = "Copy", Command = ApplicationCommands.Copy };
        var sidebar = new MenuItem { Header = "Sidebar (F4)" };
        var menu = new ContextMenu { Items = { open, recent, copy, sidebar } };
        var items = new[] { open, recent, (MenuItem)recent.Items[0], copy, sidebar };
        var keys = items.Select(item => (string)item.Header).ToArray();
        var translate = typeof(UiTranslator).GetMethod("TranslateNow", BindingFlags.NonPublic | BindingFlags.Static)!;

        foreach (var language in new[] { Loc.English, Loc.Thai, Loc.English })
        {
            Loc.Language = language;
            translate.Invoke(null, [menu]);
            for (var i = 0; i < items.Length; i++)
            {
                var item = items[i];
                Assert.NotEqual(keys[i], Loc.InThai(keys[i]));
                Assert.Equal(Loc.T(keys[i]), AutomationProperties.GetName(item));
                Assert.Equal(Loc.T(keys[i]), new MenuItemAutomationPeer(item).GetName());
            }
        }
        return true;
    });

    [Theory]
    [InlineData("Views/DigitalSignDialog.xaml", "IdList", "AccessibilityName")]
    [InlineData("Views/DigitalSignDialog.xaml", "HandwrittenChoice", "Label")]
    [InlineData("Views/CertifiedCopyDialog.xaml", "SignatureChoice", "Label")]
    [InlineData("Views/ScanDialog.xaml", "PageList", "PageLabel")]
    [InlineData("Views/ScanDialog.xaml", "Devices", "Name")]
    [InlineData("Views/ScanDialog.xaml", "Sources", "Text")]
    [InlineData("Views/ScanDialog.xaml", "Colors", "Text")]
    [InlineData("Views/ThaiAddressFields.xaml", "ProvinceInput", "AccessibilityName")]
    [InlineData("Views/ThaiAddressFields.xaml", "DistrictInput", "AccessibilityName")]
    [InlineData("Views/ThaiAddressFields.xaml", "SubdistrictInput", "AccessibilityName")]
    [InlineData("Views/ThaiAddressFields.xaml", "PostcodeInput", "Postcode")]
    [InlineData("Views/TrustedCertificatesDialog.xaml", "CertificateList", "Description")]
    [InlineData("Views/FileListDialog.xaml", "FileList", "Name")]
    [InlineData("MainWindow.xaml", "ThumbnailList", "AccessibilityName")]
    [InlineData("MainWindow.xaml", "ReadingMarkList", "Name")]
    public void Object_item_containers_bind_to_a_display_label(string file, string controlName, string label)
    {
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var document = XDocument.Load(Path.Combine(AppSource(), file));
        var control = Assert.Single(document.Descendants(), element => (string?)element.Attribute(xaml + "Name") == controlName);
        var style = (string?)control.Attribute("ItemContainerStyle") is { } resource
            ? Assert.Single(document.Descendants(), element => element.Name.LocalName == "Style"
                && resource == $"{{StaticResource {(string?)element.Attribute(xaml + "Key")}}}")
            : Assert.Single(control.Elements(), element => element.Name.LocalName.EndsWith(".ItemContainerStyle", StringComparison.Ordinal));
        var name = Assert.Single(style.Descendants(), element => (string?)element.Attribute("Property") == "AutomationProperties.Name");
        Assert.Equal($"{{Binding {label}}}", (string?)name.Attribute("Value"));
    }

    [Fact]
    public void Lists_with_inline_item_templates_name_their_generated_containers()
    {
        XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var source = AppSource();
        var files = Directory.EnumerateFiles(Path.Combine(source, "Views"), "*.xaml", SearchOption.AllDirectories)
            .Append(Path.Combine(source, "MainWindow.xaml"));
        var unnamed = from file in files
                      from list in XDocument.Load(file).Descendants(wpf + "ListBox")
                      where list.Element(wpf + "ListBox.ItemTemplate") is not null
                      let style = list.Element(wpf + "ListBox.ItemContainerStyle")
                      where style is null || !style.Descendants(wpf + "Setter")
                          .Any(setter => (string?)setter.Attribute("Property") == "AutomationProperties.Name")
                      select $"{Path.GetFileName(file)}: {list.Attribute(xaml + "Name")?.Value ?? list.Attribute("ItemsSource")?.Value}";
        Assert.Empty(unnamed);
    }

    // Check Type.Member and {x:Static Type.Member} for the five built-in WPF command classes (B-031).
    [Fact]
    public void Buttons_with_built_in_commands_have_a_translatable_name()
    {
        XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        string[] commandTypes = ["ApplicationCommands", "NavigationCommands", "EditingCommands", "ComponentCommands", "MediaCommands"];
        var source = AppSource();
        var files = Directory.EnumerateFiles(Path.Combine(source, "Views"), "*.xaml", SearchOption.AllDirectories)
            .Append(Path.Combine(source, "MainWindow.xaml"));
        var unnamed = from file in files
                      from button in XDocument.Load(file).Descendants(wpf + "Button")
                      let command = ((string?)button.Attribute("Command"))?.Trim() ?? string.Empty
                      let member = command.StartsWith("{x:Static ", StringComparison.Ordinal) && command.EndsWith('}')
                          ? command["{x:Static ".Length..^1].Trim()
                          : command
                      where commandTypes.Any(type => member.StartsWith(type + ".", StringComparison.Ordinal))
                      where string.IsNullOrWhiteSpace((string?)button.Attribute("AutomationProperties.Name"))
                          && string.IsNullOrWhiteSpace((string?)button.Attribute("Content"))
                      select $"{Path.GetFileName(file)}: {command}";
        Assert.Empty(unnamed);
    }

    private static string AppSource()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var source = Path.Combine(directory.FullName, "src", "Yrk.PdfStudio.App");
            if (Directory.Exists(source)) return source;
        }
        throw new DirectoryNotFoundException("Cannot locate the application XAML.");
    }
}
