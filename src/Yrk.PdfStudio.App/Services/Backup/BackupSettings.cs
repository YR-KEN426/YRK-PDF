using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Yrk.PdfStudio.App.Services.Backup;

internal static class BackupSettings
{
    internal const string Path = "settings.json";
    private const string RecentTools = nameof(AppSettings.RecentTools);

    // Keep the other properties (including ones a newer version may have written).
    internal static byte[] ExcludeHistory(byte[] source, string? localPath = null)
    {
        var settings = Parse(source) ?? throw BackupFormat.Invalid();
        var changed = settings.Remove(RecentTools);
        if (localPath is not null && ReadLocalHistory(localPath, out var history))
        {
            settings[RecentTools] = history;
            changed = true;
        }
        return changed ? JsonSerializer.SerializeToUtf8Bytes(settings) : source;
    }

    private static bool ReadLocalHistory(string path, out JsonNode? history)
    {
        history = null;
        var bytes = BackupFormat.ReadBounded(path, BackupFormat.MaxFileBytes);
        try
        {
            if (Parse(bytes) is not { } settings || !settings.TryGetPropertyValue(RecentTools, out var value))
                return false;
            history = value?.DeepClone();
            return true;
        }
        catch (JsonException) { return false; }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static JsonObject? Parse(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes, writable: false));
        return JsonNode.Parse(reader.ReadToEnd()) as JsonObject;
    }
}
