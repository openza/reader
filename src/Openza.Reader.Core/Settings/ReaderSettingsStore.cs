using System.Text.Json;

namespace Openza.Reader.Settings;

public enum ReaderViewMode { Preview, Raw, SideBySide }

public enum ReaderColorTheme { System, Light, Dark, Sepia }

public sealed class ReaderPreferences
{
    public ReaderViewMode ViewMode { get; set; } = ReaderViewMode.Preview;
    public ReaderColorTheme Theme { get; set; } = ReaderColorTheme.System;
    public bool AllowRemoteImages { get; set; } = true;
    public bool ShowDocumentStats { get; set; } = true;
}

/// <summary>Where setting values are kept: strings and yes/no values under a name.</summary>
public interface ISettingValues
{
    object? Get(string key);
    void Set(string key, object value);
    void Remove(string key);
}

/// <summary>
/// Settings and recent files under the same names and values as the first Store version,
/// so an update keeps what the reader had chosen.
/// </summary>
public sealed class ReaderSettingsStore(ISettingValues values)
{
    private const string ViewModeKey = "DefaultViewMode";
    private const string ThemeKey = "ReaderTheme";
    private const string RemoteImagesKey = "RemoteImages";
    private const string StatsKey = "ShowDocumentStats";
    private const string RecentKey = "RecentFiles";
    private const string SidebarKey = "SidebarOpen";
    private const int RecentLimit = 8;

    private static readonly StringComparer Paths =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public ReaderPreferences Load() => new()
    {
        ViewMode = Read(ViewModeKey, ReaderViewMode.Preview),
        Theme = Read(ThemeKey, ReaderColorTheme.System),
        AllowRemoteImages = !string.Equals(values.Get(RemoteImagesKey) as string, "Block", StringComparison.OrdinalIgnoreCase),
        ShowDocumentStats = values.Get(StatsKey) as bool? ?? true
    };

    public void Save(ReaderPreferences preferences)
    {
        values.Set(ViewModeKey, preferences.ViewMode.ToString());
        values.Set(ThemeKey, preferences.Theme.ToString());
        values.Set(RemoteImagesKey, preferences.AllowRemoteImages ? "Allow" : "Block");
        values.Set(StatsKey, preferences.ShowDocumentStats);
    }

    // For a theme change alone, so it cannot write back older values of the other settings.
    public void SaveTheme(ReaderColorTheme theme) => values.Set(ThemeKey, theme.ToString());

    // Null until the reader has shown or hidden it once; after that it stays as they left it.
    public bool? LoadSidebarOpen() => values.Get(SidebarKey) as bool?;

    public void SaveSidebarOpen(bool open) => values.Set(SidebarKey, open);

    public IReadOnlyList<string> LoadRecentFiles()
    {
        if (values.Get(RecentKey) is not string json) return [];
        try
        {
            return (JsonSerializer.Deserialize<List<string>>(json) ?? [])
                .Where(File.Exists).Distinct(Paths).Take(RecentLimit).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public void AddRecentFile(string path)
    {
        var files = LoadRecentFiles().Where(item => !Paths.Equals(item, path)).Prepend(path).Take(RecentLimit).ToList();
        values.Set(RecentKey, JsonSerializer.Serialize(files));
    }

    public void ClearRecentFiles() => values.Remove(RecentKey);

    private T Read<T>(string key, T fallback) where T : struct =>
        Enum.TryParse(values.Get(key) as string, ignoreCase: true, out T result) ? result : fallback;
}

/// <summary>A settings file, for builds that are not installed as a Windows package.</summary>
public sealed class JsonSettingValues : ISettingValues
{
    private readonly string _path;
    private readonly Dictionary<string, JsonElement> _values = [];

    public JsonSettingValues(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                _values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            // A settings file that cannot be read means starting with the defaults.
        }
    }

    public object? Get(string key) =>
        !_values.TryGetValue(key, out var value) ? null
        : value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };

    public void Set(string key, object value)
    {
        _values[key] = JsonSerializer.SerializeToElement(value);
        Write();
    }

    public void Remove(string key)
    {
        _values.Remove(key);
        Write();
    }

    /// <summary>Set when the last write failed, so the app can say so.</summary>
    public bool WriteFailed { get; private set; }

    private void Write()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_values));
            File.Move(_path + ".tmp", _path, overwrite: true);
            WriteFailed = false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            WriteFailed = true;
        }
    }
}
