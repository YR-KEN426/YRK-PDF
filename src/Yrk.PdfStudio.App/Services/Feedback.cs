using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Documents;

namespace Yrk.PdfStudio.App.Services;

/// <summary>
/// Where people send suggestions and problem reports. The app itself sends nothing: these open the
/// browser or the email program, and the person decides what to send. An empty link hides its button.
/// </summary>
public static class Feedback
{
    /// <summary>A Google Form for suggestions and problems (no account needed).</summary>
    public const string FormUrl = "https://docs.google.com/forms/d/e/1FAIpQLSd-H6KQaZ6cZFB6L73aECFCWo84fS7jO5z4AyMol7P8mzGuJQ/viewform";

    /// <summary>The support address (forwarded by the YRK LAB domain).</summary>
    public const string SupportEmail = "support@yrklab.com";

    /// <summary>The address for feedback by email (every build uses the support address).</summary>
    public const string Email = SupportEmail;

    /// <summary>
    /// GitHub Issues of the source repository (needs a GitHub account). Not used yet; to show it in the menu,
    /// set it to https://github.com/YR-KEN426/YRK-PDF/issues/new/choose
    /// </summary>
    public const string IssuesUrl = "";

    /// <summary>What helps to answer a report: the version and Windows, nothing about the user or their files.</summary>
    public static string ProgramInfo(string version) =>
        $"YRK PDF {version}\n{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})\n" +
        $"Language: {Loc.Language}";

    /// <summary>The download page: newest version, features and answers to common questions.</summary>
    public const string WebsiteUrl = "https://pdf.yrklab.com/";

    /// <summary>The tools that run in the browser, with fewer functions than this program.</summary>
    public const string WebVersionUrl = "https://pdfweb.yrklab.com/";

    /// <summary>GitHub Sponsors for supporters outside Thailand.</summary>
    public const string GitHubSponsorsUrl = "https://github.com/sponsors/YR-KEN426";

    /// <summary>Ko-fi for support by credit/debit card, including payments in Thai baht.</summary>
    public const string KoFiUrl = "https://ko-fi.com/yrklab";

    /// <summary>
    /// Where "Support the developer" goes. The Store build opens the website's support section in the browser
    /// (English page for English); every other build returns null and shows the support window instead.
    /// </summary>
    internal static string? SupportTarget(bool storeBuild, bool thai) =>
        !storeBuild ? null : thai ? WebsiteUrl + "#support" : WebsiteUrl + "en/#support";

    public static void Open(string target) =>
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });

    /// <summary>Opens a link or folder; says so when Windows can't.</summary>
    public static void TryOpen(Window owner, string target)
    {
        try
        {
            Open(target);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            new DialogService(owner).ShowError(ErrorCatalog.FileOpenExternal, ex);
        }
    }

    /// <summary>A link to the website (shown without "https://") for a TextBlock of <paramref name="owner"/>.</summary>
    public static Hyperlink WebsiteLink(Window owner) => PageLink(owner, WebsiteUrl);

    /// <summary>A link to the web version, shown the same way.</summary>
    public static Hyperlink WebVersionLink(Window owner) => PageLink(owner, WebVersionUrl);

    private static Hyperlink PageLink(Window owner, string url)
    {
        var link = new Hyperlink(new Run(url["https://".Length..].TrimEnd('/'))) { NavigateUri = new Uri(url) };
        link.RequestNavigate += (_, e) =>
        {
            TryOpen(owner, url);
            e.Handled = true;
        };
        return link;
    }

    /// <summary>A mailto link to the support address for a TextBlock of <paramref name="owner"/>.</summary>
    public static Hyperlink SupportEmailLink(Window owner)
    {
        var link = new Hyperlink(new Run(SupportEmail)) { NavigateUri = new Uri("mailto:" + SupportEmail) };
        link.RequestNavigate += (_, e) =>
        {
            TryOpen(owner, "mailto:" + SupportEmail);
            e.Handled = true;
        };
        return link;
    }

    /// <summary>A new email with the subject and the program information filled in.</summary>
    public static string MailTo(string version) =>
        $"mailto:{Email}?subject={Uri.EscapeDataString($"YRK PDF {version}")}" +
        $"&body={Uri.EscapeDataString(Loc.T("Please describe the problem or suggestion here:") + "\n\n\n\n---\n" + ProgramInfo(version))}";
}
