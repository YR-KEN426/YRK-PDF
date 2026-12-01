using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.Core.Tests;

public class SupportTargetTests
{
    [Fact]
    public void Store_build_opens_the_website_support_section_in_the_program_language()
    {
        Assert.Equal("https://pdf.yrklab.com/#support", Feedback.SupportTarget(storeBuild: true, thai: true));
        Assert.Equal("https://pdf.yrklab.com/en/#support", Feedback.SupportTarget(storeBuild: true, thai: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Other_builds_keep_the_support_window(bool thai) =>
        Assert.Null(Feedback.SupportTarget(storeBuild: false, thai));

    [Fact]
    public void Main_window_asks_for_the_target_instead_of_always_creating_the_support_dialog()
    {
        var source = File.ReadAllText(Path.Combine(FindRoot(), "src", "Yrk.PdfStudio.App", "MainWindow.xaml.cs"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(source, @"new Views\.SupportDialog"));
        Assert.Contains("Feedback.SupportTarget(Services.PackageIdentity.IsStoreBuild", source);
    }

    [Fact]
    public void Support_email_is_the_agreed_address() => Assert.Equal("support@yrklab.com", Feedback.SupportEmail);

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "YrkPdfStudio.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
