using Avalonia.Controls;
using Openza.Reader.Settings;

namespace Openza.Reader.Avalonia.Views;

public sealed partial class SettingsView : UserControl
{
    public event Action? Changed;
    public event Action? ClearRequested;

    public SettingsView() : this(new ReaderPreferences(), 0) { }

    public SettingsView(ReaderPreferences preferences, int recentFiles)
    {
        InitializeComponent();
        ViewPicker.ItemsSource = new[] { "Preview", "Raw", "Side by side" };
        ViewPicker.SelectedIndex = (int)preferences.ViewMode;
        ThemePicker.ItemsSource = new[] { "System", "Light", "Dark", "Sepia" };
        ThemePicker.SelectedIndex = (int)preferences.Theme;
        ImagesPicker.ItemsSource = new[] { "Allow", "Block" };
        ImagesPicker.SelectedIndex = preferences.AllowRemoteImages ? 0 : 1;
        StatsSwitch.IsChecked = preferences.ShowDocumentStats;
        ShowCount(recentFiles);

        ViewPicker.SelectionChanged += (_, _) => { preferences.ViewMode = (ReaderViewMode)ViewPicker.SelectedIndex; Changed?.Invoke(); };
        ThemePicker.SelectionChanged += (_, _) => { preferences.Theme = (ReaderColorTheme)ThemePicker.SelectedIndex; Changed?.Invoke(); };
        ImagesPicker.SelectionChanged += (_, _) => { preferences.AllowRemoteImages = ImagesPicker.SelectedIndex == 0; Changed?.Invoke(); };
        StatsSwitch.IsCheckedChanged += (_, _) => { preferences.ShowDocumentStats = StatsSwitch.IsChecked == true; Changed?.Invoke(); };
        ClearButton.Click += (_, _) => { ClearRequested?.Invoke(); ShowCount(0); };
    }

    private void ShowCount(int count)
    {
        RecentCount.Text = count switch { 0 => "No recent files", 1 => "1 recent file", _ => $"{count} recent files" };
        ClearButton.IsEnabled = count > 0;
    }
}
