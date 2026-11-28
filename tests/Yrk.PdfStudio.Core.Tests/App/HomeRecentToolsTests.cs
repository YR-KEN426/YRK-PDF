using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.Core.Tests;

/// <summary>The "Recently used" tools row of the start page: the ids kept in settings.json, the defaults, and what clears them.</summary>
[Collection("WPF Application")]
public sealed class HomeRecentToolsTests : IDisposable
{
    private static readonly string[] Known = ["combine", "compress", "word", "sign", "split", "etax", "dwg", "stamp"];
    private static readonly string[] Defaults = ["combine", "compress", "word", "sign"];
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(PrivateTempDirectory.Path, "home-tools-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly IDisposable _storage;

    public HomeRecentToolsTests() => _storage = HomeRecentTools.UseStorage(Path.Combine(_folder, "settings.json"));

    public void Dispose() => _storage.Dispose();

    [Fact]
    public void Nothing_used_shows_the_four_defaults()
    {
        Assert.Equal(Defaults, HomeRecentTools.Resolve([], Known, useHistory: true));
        Assert.Equal(Defaults, HomeRecentTools.Resolve(null, Known, useHistory: true));
    }

    [Fact]
    public void A_tool_goes_to_the_front_once_and_the_list_keeps_four()
    {
        var history = new List<string>();
        foreach (var id in new[] { "split", "etax", "dwg", "stamp" }) history = HomeRecentTools.Push(history, id, Known);
        Assert.Equal(new[] { "stamp", "dwg", "etax", "split" }, history);
        history = HomeRecentTools.Push(history, "etax", Known); // Moves up, no copy.
        Assert.Equal(new[] { "etax", "stamp", "dwg", "split" }, history);
        history = HomeRecentTools.Push(history, "word", Known); // Fifth: the oldest leaves.
        Assert.Equal(new[] { "word", "etax", "stamp", "dwg" }, history);
    }

    [Fact]
    public void A_short_history_is_filled_from_the_defaults_that_are_not_in_it_yet()
    {
        Assert.Equal(new[] { "compress", "combine", "word", "sign" }, HomeRecentTools.Resolve(["compress"], Known, useHistory: true));
        Assert.Equal(new[] { "etax", "dwg", "combine", "compress" }, HomeRecentTools.Resolve(["etax", "dwg"], Known, useHistory: true));
        Assert.Equal(new[] { "sign", "word", "combine", "compress" }, HomeRecentTools.Resolve(["sign", "word"], Known, useHistory: true));
    }

    [Fact]
    public void With_the_option_off_the_defaults_are_shown_and_the_history_is_not_used()
    {
        Assert.Equal(Defaults, HomeRecentTools.Resolve(["etax", "dwg"], Known, useHistory: false));
    }

    [Fact]
    public void An_unknown_or_repeated_id_is_skipped_without_trouble()
    {
        Assert.Equal(new[] { "etax", "combine", "compress", "word" },
            HomeRecentTools.Resolve(["gone-tool", null, "etax", "etax", "", "Etax"], Known, useHistory: true));
        Assert.Equal(new[] { "etax" }, HomeRecentTools.Push(["gone-tool", null], "etax", Known));
        Assert.DoesNotContain("not-a-tool", HomeRecentTools.Push(["etax"], "not-a-tool", Known));
    }

    [Fact]
    public void Record_keeps_only_ids_in_settings_and_clear_forgets_them()
    {
        HomeRecentTools.Record("etax", Known);
        HomeRecentTools.Record("dwg", Known);
        HomeRecentTools.Record("not-a-tool", Known);
        HomeRecentTools.Record("etax", Known);
        Assert.Equal(new[] { "etax", "dwg" }, HomeRecentTools.Load());
        var text = File.ReadAllText(Path.Combine(_folder, "settings.json"));
        Assert.Contains("RecentTools", text);
        Assert.DoesNotContain(".pdf", text);

        var raised = 0;
        void OnCleared(object? sender, EventArgs e) => raised++;
        HomeRecentTools.Cleared += OnCleared;
        try { Assert.True(HomeRecentTools.Clear()); }
        finally { HomeRecentTools.Cleared -= OnCleared; }
        Assert.Equal(1, raised);
        Assert.Empty(HomeRecentTools.Load());
    }

    [Fact]
    public void Clear_reports_a_failed_save_and_leaves_history_available_for_retry()
    {
        HomeRecentTools.Record("dwg", Known);
        var file = Path.Combine(_folder, "settings.json");
        var raised = false;
        void OnCleared(object? sender, EventArgs e) => raised = true;
        HomeRecentTools.Cleared += OnCleared;
        try
        {
            // Reading succeeds, while replacing the file requires delete sharing.
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.False(HomeRecentTools.Clear());
            Assert.False(raised);
            Assert.Equal("dwg", Assert.Single(HomeRecentTools.Load()));

            Assert.True(HomeRecentTools.Clear());
            Assert.True(raised);
            Assert.Empty(HomeRecentTools.Load());
        }
        finally { HomeRecentTools.Cleared -= OnCleared; }
    }

    [Fact]
    public void Settings_with_unknown_ids_or_no_field_load_without_trouble()
    {
        var file = Path.Combine(_folder, "settings.json");
        File.WriteAllText(file, "{\"RecentTools\":[\"old-tool\",\"dwg\"]}");
        Assert.Equal(new[] { "dwg", "combine", "compress", "word" }, HomeRecentTools.Resolve(HomeRecentTools.Load(), Known, useHistory: true));
        File.WriteAllText(file, "{\"RecentTools\":null}");
        Assert.Equal(Defaults, HomeRecentTools.Resolve(HomeRecentTools.Load(), Known, useHistory: true));
        File.WriteAllText(file, "{}");
        Assert.Empty(HomeRecentTools.Load());
    }

    [Fact]
    public void The_new_texts_are_translated()
    {
        var keys = Loc.ThaiKeys.ToHashSet();
        foreach (var text in new[] { "Featured", "Featured tools", "Recently used",
                     "Recently used tools could not be cleared. Close other programs that may be using the settings and try again.",
                     "The 4 tools you used most recently are kept on this computer (tool names only, no file names) for the Recently used row on the start page." })
            Assert.Contains(text, keys);
        Assert.Equal("เครื่องมือเด่น", Loc.InThai("Featured tools"));
        Assert.Equal("เครื่องมือเด่น", Loc.InThai("Featured"));
        Assert.Equal("ใช้ล่าสุด", Loc.InThai("Recently used"));
    }
}
