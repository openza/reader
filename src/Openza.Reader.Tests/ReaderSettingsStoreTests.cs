using Openza.Reader.Settings;
using Xunit;

namespace Openza.Reader.Tests;

public sealed class ReaderSettingsStoreTests
{
    private sealed class Memory : ISettingValues
    {
        public readonly Dictionary<string, object> Values = [];
        public object? Get(string key) => Values.GetValueOrDefault(key);
        public void Set(string key, object value) => Values[key] = value;
        public void Remove(string key) => Values.Remove(key);
    }

    [Fact]
    public void Sidebar_is_undecided_until_used_then_stays_as_left()
    {
        var saved = new Memory();
        Assert.Null(new ReaderSettingsStore(saved).LoadSidebarOpen());
        new ReaderSettingsStore(saved).SaveSidebarOpen(true);
        Assert.True(new ReaderSettingsStore(saved).LoadSidebarOpen());
        new ReaderSettingsStore(saved).SaveSidebarOpen(false);
        Assert.False(new ReaderSettingsStore(saved).LoadSidebarOpen());
    }

    [Fact]
    public void A_theme_change_leaves_the_other_settings_as_saved()
    {
        var saved = new Memory();
        saved.Values["RemoteImages"] = "Block";

        new ReaderSettingsStore(saved).SaveTheme(ReaderColorTheme.Dark);

        Assert.Equal("Block", saved.Values["RemoteImages"]);
        Assert.Equal(ReaderColorTheme.Dark, new ReaderSettingsStore(saved).Load().Theme);
    }

    [Fact]
    public void Reads_what_the_first_Store_version_saved()
    {
        var file = Path.GetTempFileName();
        var saved = new Memory();
        saved.Values["DefaultViewMode"] = "SideBySide";
        saved.Values["ReaderTheme"] = "Sepia";
        saved.Values["RemoteImages"] = "Block";
        saved.Values["ShowDocumentStats"] = false;
        saved.Values["RecentFiles"] = System.Text.Json.JsonSerializer.Serialize(new[] { file, file + ".gone" });
        var store = new ReaderSettingsStore(saved);

        var preferences = store.Load();

        Assert.Equal(ReaderViewMode.SideBySide, preferences.ViewMode);
        Assert.Equal(ReaderColorTheme.Sepia, preferences.Theme);
        Assert.False(preferences.AllowRemoteImages);
        Assert.False(preferences.ShowDocumentStats);
        Assert.Equal([file], store.LoadRecentFiles());
        File.Delete(file);
    }

    [Fact]
    public void Settings_file_keeps_values_between_runs()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(folder, "settings.json");
        new ReaderSettingsStore(new JsonSettingValues(path)).Save(new ReaderPreferences { Theme = ReaderColorTheme.Dark, ShowDocumentStats = false });

        var again = new ReaderSettingsStore(new JsonSettingValues(path)).Load();

        Assert.Equal(ReaderColorTheme.Dark, again.Theme);
        Assert.False(again.ShowDocumentStats);
        Directory.Delete(folder, recursive: true);
    }
}
