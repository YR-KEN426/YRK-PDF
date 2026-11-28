using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CommunityToolkit.Mvvm.Input;
using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

/// <summary>The "Recently used" row, the "Featured tools" heading and the duplicate-name line, in a real MainWindow.</summary>
public sealed partial class HomePageTests
{
    private static string[] RecentToolIds(MainWindow window) =>
        WpfTestApp.Descendants(Find<Panel>(window, "HomeRecentToolsPanel")).OfType<Button>().Select(b => (string)b.Tag).ToArray();

    private static void ClickCard(MainWindow window, string id) =>
        Cards(window).Single(b => (string)b.Tag == id).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static void ShowToolWindow(MainWindow owner, Window dialog)
    {
        dialog.Owner = owner;
        dialog.ShowActivated = false;
        dialog.ShowInTaskbar = false;
        dialog.Show();
        try { PumpUntil(() => dialog.IsLoaded); }
        finally { dialog.Close(); }
    }

    private static void OpenAmountDialog(AppTestHarness app, MainWindow window) =>
        app.Dialogs.Answer(nameof(IDialogService.AskAmountWords), (Func<object?[], object?>)(_ =>
        {
            ShowToolWindow(window, new AmountWordsDialog(false));
            return null;
        }));

    [Fact]
    public void The_recent_tools_row_is_above_the_featured_tools_and_shows_the_defaults_at_first()
    {
        WithWindow((app, window, _) =>
        {
            var row = Find<StackPanel>(window, "HomeRecentToolsPanel");
            Assert.Equal(Visibility.Visible, row.Visibility);
            Assert.Equal("Recently used", Assert.IsType<TextBlock>(row.Children[0]).Text);
            var grid = Assert.Single(row.Children.OfType<UniformGrid>());
            Assert.Equal("recent", grid.Tag);
            Assert.Equal(4, grid.Columns);
            var header = Find<DockPanel>(window, "HomeFeaturedHeader");
            Assert.Equal("Featured tools", header.Children.OfType<TextBlock>().Single().Text);
            Assert.True(row.TranslatePoint(new Point(), window).Y < header.TranslatePoint(new Point(), window).Y);
            if (app.Model.ShowRecentOnHome) Assert.Empty(HomeRecentTools.Load());
            Assert.Equal(new[] { "combine", "compress", "word", "sign" }, RecentToolIds(window));
            Assert.All(grid.Children.OfType<Button>(), chip =>
            {
                Assert.Same(window.FindResource("HomeCard"), chip.Style);
                Assert.Equal(new Thickness(10, 8, 10, 8), chip.Padding);
                Assert.IsType<ToolTip>(chip.ToolTip);
                var content = Assert.IsType<Grid>(chip.Content);
                Assert.Equal(0, content.MinHeight);
                var icon = Assert.Single(content.Children.OfType<Border>());
                Assert.Equal(28, icon.Width);
                Assert.Equal(28, icon.Height);
                Assert.Equal(new CornerRadius(8), icon.CornerRadius);
                Assert.Equal(15, Assert.IsType<TextBlock>(icon.Child).FontSize);
                var title = Assert.Single(Assert.Single(content.Children.OfType<StackPanel>()).Children.OfType<TextBlock>());
                Assert.Equal(AutomationProperties.GetName(chip), title.Text);
                Assert.Equal(TextWrapping.NoWrap, title.TextWrapping);
                Assert.Equal(TextTrimming.CharacterEllipsis, title.TextTrimming);
            });

            var page = Find<ScrollViewer>(window, "HomePage");
            var featured = Cards(window);
            Assert.Equal(8, featured.Count);
            Assert.All(featured, card => Assert.True(card.TranslatePoint(new Point(0, card.ActualHeight), page).Y <= page.ViewportHeight));
        }, width: 1366, height: 768);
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
                OpenAmountDialog(app, window);
                ClickCard(window, "amount");
                Assert.Empty(HomeRecentTools.Load());
                WpfTestApp.Layout(window);
                Assert.Equal(new[] { "combine", "compress", "word", "sign" }, RecentToolIds(window));

                app.Model.ShowRecentOnHome = true;
                OpenAmountDialog(app, window);
                ClickCard(window, "amount");
                Assert.Equal(new[] { "amount" }, HomeRecentTools.Load());
                Assert.Equal(new[] { "amount", "combine", "compress", "word" }, HomeRecentTools.Resolve(HomeRecentTools.Load(), MainWindowToolIds(), true));

                PumpUntil(() => RecentToolIds(window).FirstOrDefault() == "amount");
                var chip = WpfTestApp.Descendants(Find<Panel>(window, "HomeRecentToolsPanel")).OfType<Button>().First();
                var calls = app.Dialogs.Named("AskAmountWords").Length;
                app.Dialogs.Answer("AskAmountWords", (object?)null);
                chip.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(calls + 1, app.Dialogs.Named("AskAmountWords").Length);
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
                OpenAmountDialog(app, window);
                ClickCard(window, "amount");
                Assert.Equal("amount", Assert.Single(HomeRecentTools.Load()));
                Assert.True(HomeRecentTools.Clear());
                PumpUntil(() => RecentToolIds(window).SequenceEqual(new[] { "combine", "compress", "word", "sign" }));
                Assert.Empty(HomeRecentTools.Load());
            }
            finally { app.Model.ShowRecentOnHome = original; }
        });
    }

    [Fact]
    public void Opening_from_the_tools_menu_counts_and_canceling_its_file_picker_does_not()
    {
        WithWindow((app, window, _) =>
        {
            app.Model.ShowRecentOnHome = true;
            app.Dialogs.Answer(nameof(IDialogService.AskCombine), (Func<object?[], object?>)(_ =>
            {
                ShowToolWindow(window, new FileListDialog(FileListMode.CombinePdfs, []));
                return null;
            }));
            var toolsButton = Find<Button>(window, "ToolsMenuButton");
            IAsyncRelayCommand MenuCommand(string header)
            {
                var menu = window.CreateToolsMenu(toolsButton);
                var item = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, header));
                Assert.True(item.IsEnabled);
                return Assert.IsAssignableFrom<IAsyncRelayCommand>(item.Command);
            }
            WpfTestApp.Await(MenuCommand("Combine files…").ExecuteAsync(null));
            Assert.Equal("combine", Assert.Single(HomeRecentTools.Load()));

            Assert.True(Wait(app.OpenAsync(app.CreatePdf())));
            app.Dialogs.Answer(nameof(IDialogService.PickPdfFile), (object?)null);
            WpfTestApp.Await(MenuCommand("Compare with another version…").ExecuteAsync(null));
            Assert.Single(app.Dialogs.Named(nameof(IDialogService.PickPdfFile)));

            app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), (object?)null);
            WpfTestApp.Await(MenuCommand("Save as PDF/A (for archiving)…").ExecuteAsync(null));
            Assert.Single(app.Dialogs.Named(nameof(IDialogService.PickSavePdfFile)));
            Assert.Equal("combine", Assert.Single(HomeRecentTools.Load()));
        });
    }

    [Fact]
    public void Canceling_the_start_page_file_picker_leaves_tool_history_empty()
    {
        WithWindow((app, window, _) =>
        {
            app.Model.ShowRecentOnHome = true;
            ClickCard(window, "digital");
            Assert.Single(app.Dialogs.Named(nameof(IDialogService.PickPdfFiles)));
            Assert.Empty(HomeRecentTools.Load());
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
