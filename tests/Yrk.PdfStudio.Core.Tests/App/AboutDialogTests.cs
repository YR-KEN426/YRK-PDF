using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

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

    private static Hyperlink Link(FrameworkElement dialog, string name) =>
        Assert.IsType<Hyperlink>(Assert.Single(Assert.IsType<TextBlock>(dialog.FindName(name)).Inlines));

    private static IEnumerable<string> Texts(DependencyObject parent) =>
        LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()
            .SelectMany(child => child is TextBlock block ? [block.Text] : Texts(child));
}
