using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Text.RegularExpressions;
using Yrk.PdfStudio.Testing;
using Yrk.PdfStudio.App.Views;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class AccessibilityGuardTests
{
    public static IEnumerable<object[]> Windows =>
        from entry in WindowCatalog.Cases
        from language in new[] { "en", "th" }
        select new object[] { entry.Name, language };

    [Theory]
    [MemberData(nameof(Windows))]
    public void Controls_have_names_and_dialogs_have_safe_keyboard_buttons(string name, string language)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(language, "light");
            using var fixture = new WindowFixture();
            var window = WindowCatalog.Cases.Single(c => c.Name == name).Create!(fixture);
            var failures = new HashSet<string>();
            try
            {
                window.ShowActivated = false;
                window.ShowInTaskbar = false;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -32000;
                window.Top = -32000;
                window.Show();
                void Inspect()
                {
                    WpfTestApp.Layout(window);
                    foreach (var failure in Validate(Tree(window).ToArray())) failures.Add(failure);
                }
                Inspect();
                foreach (var tabs in Tree(window).OfType<TabControl>().ToArray())
                {
                    var original = tabs.SelectedIndex;
                    for (var i = 0; i < tabs.Items.Count; i++) { tabs.SelectedIndex = i; Inspect(); }
                    tabs.SelectedIndex = original;
                }
                // These two document workspaces are modeless, not dismissible dialogs.
                if (name is not ("MainWindow" or "CompareWindow"))
                {
                    Assert.True(Tree(window).OfType<Button>().Any(b => b.IsCancel), $"{name} [{language}]: missing IsCancel");
                    Assert.True(Tree(window).OfType<Button>().Any(b => b.IsDefault), $"{name} [{language}]: missing IsDefault");
                }
            }
            finally { window.Close(); WpfTestApp.Pump(); }
            Assert.True(failures.Count == 0, $"{name} [{language}]:\n" + string.Join("\n", failures));
            return true;
        });
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject root)
    {
        var seen = new HashSet<DependencyObject>();
        var pending = new Stack<DependencyObject>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            if (!seen.Add(node)) continue;
            yield return node;
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().ToArray()) pending.Push(child);
            if (node is Visual or System.Windows.Media.Media3D.Visual3D)
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) pending.Push(VisualTreeHelper.GetChild(node, i));
        }
    }

    private static bool Words(string? text) => !string.IsNullOrWhiteSpace(text) && text.Any(char.IsLetterOrDigit)
        && !text.All(c => char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.PrivateUse || char.IsWhiteSpace(c));

    private static string OwnText(DependencyObject node) => node switch
    {
        TextBox => "", // The user's value is not a field label.
        PasswordBox => "",
        ComboBox => "", // A selected option is not a field label.
        ListBox => "",
        TextBlock block => block.Text,
        AccessText access => access.Text,
        Hyperlink link => new TextRange(link.ContentStart, link.ContentEnd).Text,
        HeaderedContentControl { Header: string text } => text,
        ContentControl { Content: string text } => text,
        HeaderedItemsControl { Header: string text } => text,
        ContentControl { Content: DependencyObject content } => string.Join(" ", Tree(content)
            .Where(n => n is TextBlock or AccessText).Select(OwnText)),
        _ => ""
    };

    private static IEnumerable<string> Validate(DependencyObject[] nodes)
    {
        var targets = nodes.OfType<Label>().Where(l => l.Target is not null && Words(OwnText(l)))
            .Select(l => l.Target!).ToHashSet();
        foreach (var node in nodes)
        {
            if (node is not (Button or ToggleButton or TextBox or PasswordBox or ComboBox or Slider or ListBox or Hyperlink)) continue;
            // Template implementation parts (scrollbar buttons, editable-combo text, password reveal)
            // belong to the named public control. Authored controls/data-template content remain checked.
            if (node is FrameworkElement { TemplatedParent: Control }) continue;
            var id = node switch
            {
                FrameworkElement { Name.Length: > 0 } element => $"{node.GetType().Name} {element.Name}",
                FrameworkElement { ToolTip: string tip } => $"{node.GetType().Name} (ToolTip: {tip})",
                FrameworkContentElement element => $"{node.GetType().Name} {element.Name}",
                _ => node.GetType().Name
            };
            var label = AutomationProperties.GetLabeledBy(node);
            var accessible = AutomationProperties.GetName(node);
            var text = OwnText(node);
            if (!Words(text) && !Words(accessible) && !(label is not null && Words(OwnText(label)))
                && !(node is UIElement ui && targets.Contains(ui)))
                yield return $"Missing accessible name: {id}";
            if (node is Button { IsDefault: true } && Destructive(text + " " + accessible))
                yield return $"Destructive default: {id}: {text} / {accessible}";
        }
    }

    private static bool Destructive(string text) => Regex.IsMatch(text,
        @"\b(Delete|Remove|Clear|Redact|Overwrite)\b|ลบ|ล้าง|ปิดทับ|เขียนทับ", RegexOptions.IgnoreCase);

    [Theory]
    [InlineData("en")]
    [InlineData("th")]
    public void Tab_follows_fields_before_right_docked_browse_and_footer_buttons(string language)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(language);
            var window = new SplitDialog(3, Path.GetTempPath(), []);
            try
            {
                window.ShowInTaskbar = false;
                window.Left = -32000;
                window.Show();
                WpfTestApp.Layout(window);
                var field = (TextBox)window.FindName("FolderInput");
                Assert.True(((Button)window.FindName("OkButton")).IsEnabled, ((TextBlock)window.FindName("Preview")).Text);
                Assert.True(field.Focus());
                Assert.True(field.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
                var browse = Assert.IsType<Button>(Keyboard.FocusedElement);
                Assert.Contains(Tree(window), n => ReferenceEquals(n, browse));
                Assert.False(browse.IsDefault || browse.IsCancel);
                Assert.True(browse.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
                Assert.Same(window.FindName("OkButton"), Keyboard.FocusedElement);
                Assert.True(((Button)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
                Assert.True(Assert.IsType<Button>(Keyboard.FocusedElement).IsCancel);
            }
            finally { window.Close(); WpfTestApp.Pump(); }
            return true;
        });
    }

    [Fact]
    public void Cleanup_keeps_enter_on_clean_up_and_esc_on_cancel()
    {
        // Enter = "Clean up" is the pre-1.2.6 behaviour (step 7 must not change behaviour);
        // blank-page removal only edits the open document and can be undone.
        Sta.Run(() =>
        {
            using var app = new WpfTestApp("en");
            var window = new ScanCleanupDialog([], [], [0]);
            try
            {
                var buttons = Tree(window).OfType<Button>().ToArray();
                Assert.Same(window.FindName("OkButton"), Assert.Single(buttons.Where(b => b.IsDefault)));
                Assert.False(((Button)window.FindName("OkButton")).IsCancel);
                Assert.Single(buttons.Where(b => b.IsCancel));
            }
            finally { window.Close(); }
            return true;
        });
    }

    [Theory]
    [InlineData("en")]
    [InlineData("th")]
    public void Tab_reaches_bottom_docked_privacy_buttons_after_settings(string language)
    {
        Sta.Run(() =>
        {
            using var app = new WpfTestApp(language);
            var window = new PrivacyDialog();
            try
            {
                window.ShowInTaskbar = false;
                window.Left = -32000;
                window.Show();
                WpfTestApp.Layout(window);
                // UI-only PrivacyDialog intentionally collapses automatic-update settings.
                var first = (CheckBox)window.FindName("ShowRecentBox");
                Assert.True(first.Focus(), "Focus ShowRecentBox");
                Assert.True(first.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)), "Tab from ShowRecentBox");
                Assert.Same(window.FindName("ClearRecentButton"), Keyboard.FocusedElement);
                var import = Tree(window).OfType<Button>().Single(b => b.Content as string ==
                    Yrk.PdfStudio.App.Localization.Loc.T("Import data…"));
                Assert.True(import.Focus(), "Focus Import");
                Assert.True(import.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)), "Tab from Import");
                var policy = Assert.IsType<Button>(Keyboard.FocusedElement);
                Assert.Equal(Yrk.PdfStudio.App.Localization.Loc.T("Read the full privacy policy"), policy.Content);
                Assert.True(policy.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)), "Tab from privacy policy");
                Assert.True(Assert.IsType<Button>(Keyboard.FocusedElement).IsCancel);
            }
            finally { window.Close(); WpfTestApp.Pump(); }
            return true;
        });
    }

    [Fact]
    public void Guard_rejects_unnamed_fields_icons_and_destructive_defaults()
    {
        Sta.Run(() =>
        {
            Assert.Equal(3, Validate([new TextBox { Text = "value" }, new Button { Content = "+" },
                new Button { Content = "Delete", IsDefault = true }]).Count());
            var input = new TextBox();
            var label = new Label { Content = "Amount", Target = input };
            Assert.Empty(Validate([input, label]));
            AutomationProperties.SetName(input, "Amount");
            Assert.Empty(Validate([input]));
            AutomationProperties.SetName(input, "");
            AutomationProperties.SetLabeledBy(input, new TextBlock { Text = "Amount" });
            Assert.Empty(Validate([input]));
            Assert.Single(Validate([new Button { Content = "ล้างข้อมูล", IsDefault = true }]));
            return true;
        });
    }
}
