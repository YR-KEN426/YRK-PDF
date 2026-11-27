using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

/// <summary>The "Recently used" row, the "Featured tools" heading and the duplicate-name line, in a real MainWindow.</summary>
public sealed partial class HomePageTests
{
    private static string[] RecentToolIds(MainWindow window) =>
        WpfTestApp.Descendants(Find<Panel>(window, "HomeRecentToolsPanel")).OfType<Button>().Select(b => (string)b.Tag).ToArray();

    private static void ClickCard(MainWindow window, string id)
    {
        var click = typeof(MainWindow).GetMethod("OnHomeCardClick", BindingFlags.Instance | BindingFlags.NonPublic)!;
        click.Invoke(window, [new Button { Tag = id }, new RoutedEventArgs()]);
    }

    [Fact]
    public void The_recent_tools_row_is_above_the_featured_tools_and_shows_the_defaults_at_first()
    {
        WithWindow((app, window, _) =>
        {
            var row = Find<StackPanel>(window, "HomeRecentToolsPanel");
            Assert.Equal(Visibility.Visible, row.Visibility);
            Assert.Equal("Recently used", Assert.IsType<TextBlock>(row.Children[0]).Text);
            Assert.Equal(4, Assert.Single(row.Children.OfType<UniformGrid>()).Columns);
            var header = Find<DockPanel>(window, "HomeFeaturedHeader");
            Assert.Equal("Featured tools", header.Children.OfType<TextBlock>().Single().Text);
            Assert.True(row.TranslatePoint(new Point(), window).Y < header.TranslatePoint(new Point(), window).Y);
            if (app.Model.ShowRecentOnHome) Assert.Empty(HomeRecentTools.Load());
            Assert.Equal(new[] { "combine", "compress", "word", "sign" }, RecentToolIds(window));
        });
    }

    [Fact]
    public void Starting_a_tool_is_remembered_only_while_the_recent_option_is_on()
    {
        WithWindow((app, window, _) =>
        {
            var original = app.Model.ShowRecentOnHome;
            try
            {
                app.Model.ShowRecentOnHome = false;
                app.Dialogs.Answer("AskAmountWords", (object?)null);
                ClickCard(window, "amount");
                Assert.Empty(HomeRecentTools.Load());
                WpfTestApp.Layout(window);
                Assert.Equal(new[] { "combine", "compress", "word", "sign" }, RecentToolIds(window));

                app.Model.ShowRecentOnHome = true;
                app.Dialogs.Answer("AskAmountWords", (object?)null);
                ClickCard(window, "amount");
                Assert.Equal(new[] { "amount" }, HomeRecentTools.Load());
                Assert.Equal(new[] { "amount", "combine", "compress", "word" }, HomeRecentTools.Resolve(HomeRecentTools.Load(), MainWindowToolIds(), true));
            }
            finally { app.Model.ShowRecentOnHome = original; }
        });
    }

    [Fact]
    public void Clearing_the_history_puts_the_defaults_back_on_the_page()
    {
        WithWindow((app, window, _) =>
        {
            var original = app.Model.ShowRecentOnHome;
            try
            {
                app.Model.ShowRecentOnHome = true;
                app.Dialogs.Answer("AskAmountWords", (object?)null);
                ClickCard(window, "amount");
                HomeRecentTools.Clear();
                PumpUntil(() => RecentToolIds(window).SequenceEqual(new[] { "combine", "compress", "word", "sign" }));
                Assert.Empty(HomeRecentTools.Load());
            }
            finally { app.Model.ShowRecentOnHome = original; }
        });
    }

    private static string[] MainWindowToolIds() => Tools().Select(t => t.Id).ToArray();

    [Fact]
    public void Two_recent_files_with_the_same_name_show_their_folder_and_other_files_do_not()
    {
        var folderA = Directory.CreateDirectory(Path.Combine(PrivateTempDirectory.Path + "-dup-" + Guid.NewGuid().ToString("N"), "Alpha")).FullName;
        var folderB = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(folderA)!, "Beta")).FullName;
        try
        {
            var files = new[] { Path.Combine(folderA, "Same name.pdf"), Path.Combine(folderB, "Same name.pdf"), Path.Combine(folderA, "Only one.pdf") };
            WithWindow((app, window, _) =>
            {
                foreach (var file in files) File.WriteAllText(file, "x");
                foreach (var file in files) RecentFiles.Add(file);
                PumpUntil(() => ((ItemsControl)window.FindName("HomeRecentRows")).Items.Count == 3);
                var rows = ((ItemsControl)window.FindName("HomeRecentRows")).Items.Cast<RecentRow>().ToList();
                Assert.Equal("Alpha", Assert.Single(rows, r => r.Path == files[0]).FolderHint);
                Assert.Equal("Beta", Assert.Single(rows, r => r.Path == files[1]).FolderHint);
                Assert.Equal("", Assert.Single(rows, r => r.Path == files[2]).FolderHint);
                Assert.EndsWith("Alpha", Assert.Single(rows, r => r.Path == files[0]).Detail);
            });
        }
        finally { Directory.Delete(Path.GetDirectoryName(folderA)!, true); }
    }

    [Fact]
    public void The_same_file_written_two_ways_is_one_recent_line()
    {
        WithWindow((app, window, _) =>
        {
            var folder = Directory.CreateDirectory(PrivateTempDirectory.Path + "-documents-" + Guid.NewGuid().ToString("N")).FullName;
            var path = Path.Combine(folder, "Same File.pdf");
            File.WriteAllText(path, "x");
            RecentFiles.Add(path);
            RecentFiles.Add(path.ToUpperInvariant());
            RecentFiles.Add(path.Replace('\\', '/'));
            RecentFiles.Add(@"\\?\" + path);
            Assert.Single(RecentFiles.Items);
            Assert.True(RecentFiles.SameFile(path, path.ToLowerInvariant() + @"\..\" + Path.GetFileName(path).ToLowerInvariant()));
            Assert.False(RecentFiles.SameFile(path, Path.Combine(folder, "Other.pdf")));
        });
    }
}
