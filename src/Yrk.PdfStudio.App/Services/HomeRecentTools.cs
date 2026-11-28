namespace Yrk.PdfStudio.App.Services;

/// <summary>
/// The "Recently used" tools row of the start page: the ids of the 4 tools opened last, newest first, kept only in
/// settings.json on this computer. No file names and no counts are kept. When the history is short (or the option "Show
/// recent files on the start page" is off) the row is filled from <see cref="Defaults"/>.
/// </summary>
public static class HomeRecentTools
{
    public const int Count = 4;

    /// <summary>What the row shows before anything was used, and what fills the gaps.</summary>
    public static readonly string[] Defaults = ["combine", "compress", "word", "sign"];

    private static readonly AsyncLocal<string?> StoragePath = new();

    /// <summary>Raised after the history was cleared, so a page that shows it can look again.</summary>
    public static event EventHandler? Cleared;

    /// <summary>Tests keep the history in their own settings file instead of the user's.</summary>
    internal static IDisposable UseStorage(string path)
    {
        var previous = StoragePath.Value;
        StoragePath.Value = path;
        return new Scope(() => StoragePath.Value = previous);
    }

    private sealed class Scope(Action restore) : IDisposable
    {
        private Action? _restore = restore;
        public void Dispose() => Interlocked.Exchange(ref _restore, null)?.Invoke();
    }

    /// <summary>The ids kept in settings.json (as written; may hold ids this version does not know).</summary>
    public static IReadOnlyList<string> Load() => (AppSettings.Load(StoragePath.Value).RecentTools ?? []).ToList();

    /// <summary>Puts a tool at the front of the history. An id that is not a known tool is ignored.</summary>
    public static void Record(string id, IReadOnlyCollection<string> knownIds)
    {
        if (!knownIds.Contains(id, StringComparer.Ordinal)) return;
        AppSettings.Update(settings => settings.RecentTools = Push(settings.RecentTools, id, knownIds), StoragePath.Value);
    }

    /// <summary>Forgets the history and reports whether the settings were saved.</summary>
    public static bool Clear()
    {
        if (!AppSettings.TryUpdate(settings => settings.RecentTools = [], StoragePath.Value)) return false;
        Cleared?.Invoke(null, EventArgs.Empty);
        return true;
    }

    /// <summary>The history with <paramref name="id"/> in front, each tool once, only known tools, at most <see cref="Count"/>.</summary>
    public static List<string> Push(IEnumerable<string?>? history, string id, IReadOnlyCollection<string> knownIds) =>
        Known([id, .. history ?? []], knownIds).Take(Count).ToList();

    /// <summary>The 4 ids to show: the history first (when used), then the defaults that are not in it yet.</summary>
    public static List<string> Resolve(IEnumerable<string?>? history, IReadOnlyCollection<string> knownIds, bool useHistory) =>
        Known([.. useHistory ? history ?? [] : [], .. Defaults], knownIds).Take(Count).ToList();

    private static IEnumerable<string> Known(IEnumerable<string?> ids, IReadOnlyCollection<string> knownIds) =>
        ids.OfType<string>().Where(id => knownIds.Contains(id, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal);
}
