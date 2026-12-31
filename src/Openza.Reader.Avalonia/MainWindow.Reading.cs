using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Openza.Reader.Avalonia.Platform;
using Avalonia.Styling;
using FluentIcons.Avalonia;
using FluentIcons.Common;
using Openza.Reader.Settings;

namespace Openza.Reader.Avalonia;

// The "Aa" panel: text size, reading theme, view and focus reading.
public sealed partial class MainWindow
{
    private readonly TextBlock _textSize = new() { Width = 48, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<(Func<bool> IsChosen, SymbolIcon Tick)> _choices = [];

    private readonly List<Control> _viewChoices = [];

    private Button ReadingButton()
    {
        var button = BarButton("Text, theme and view", Symbol.TextFont);
        button.Content = new TextBlock { Text = "Aa", FontSize = 15, FontWeight = FontWeight.SemiBold };

        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var panel = new StackPanel { Width = 220, Spacing = 2 };

        var smaller = BarButton("Smaller text (Ctrl+-)", Symbol.Subtract);
        var bigger = BarButton("Bigger text (Ctrl++)", Symbol.Add);
        smaller.Click += async (_, _) => await ZoomAsync(-0.1);
        bigger.Click += async (_, _) => await ZoomAsync(0.1);
        var size = new DockPanel { LastChildFill = false };
        var label = new TextBlock { Text = "Text size", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(label, Dock.Left);
        size.Children.Add(label);
        foreach (var control in new Control[] { bigger, _textSize, smaller })
        {
            DockPanel.SetDock(control, Dock.Right);
            size.Children.Add(control);
        }
        panel.Children.Add(size);

        panel.Children.Add(Line());
        foreach (var theme in Enum.GetValues<ReaderColorTheme>())
            panel.Children.Add(Choice(theme == ReaderColorTheme.System ? "System theme" : theme.ToString(),
                () => _preferences.Theme == theme, async () =>
                {
                    _preferences.Theme = theme;
                    _store.SaveTheme(theme);
                    ApplyReadingColours();
                    await ReloadAsync();
                }));

        var viewLine = Line();
        panel.Children.Add(viewLine);
        _viewChoices.Add(viewLine);
        foreach (var (title, mode) in new[]
                 {
                     ("Preview", ReaderViewMode.Preview), ("Raw Markdown", ReaderViewMode.Raw), ("Side by side", ReaderViewMode.SideBySide)
                 })
        {
            var choice = Choice(title, () => _view == mode, () => Do(() => SetView(mode)));
            panel.Children.Add(choice);
            _viewChoices.Add(choice);
        }

        panel.Children.Add(Line());
        panel.Children.Add(Choice("Focus reading (F11)", () => false, () => Do(() =>
        {
            flyout.Hide();
            SetFocusMode(true);
        })));

        flyout.Content = panel;
        flyout.Opening += (_, _) =>
        {
            foreach (var choice in _viewChoices) choice.IsVisible = _feed is null;
            UpdateReadingPanel();
        };
        button.Flyout = flyout;
        return button;
    }

    // The bar and menus around the page follow the reading theme, so they never stay white above
    // a dark or cream page. High contrast keeps the system's colours.
    internal void ApplyReadingColours()
    {
        var theme = HighContrast.Current() is null ? _preferences.Theme : ReaderColorTheme.System;

        foreach (var (key, colour) in new[]
                 {
                     ("OpenzaSurfaceBrush", "#F4ECD8"), ("OpenzaTextBrush", "#4B3526"), ("OpenzaSecondaryBrush", "#7A6554"),
                     ("OpenzaHoverBrush", "#EADCC3"), ("OpenzaListSelectedBrush", "#E7D7B8"), ("OpenzaBorderBrush", "#D9C7A8"), ("OpenzaSeparatorBrush", "#D9C7A8"),
                     ("OpenzaMenuBrush", "#FBF5E6"), ("OpenzaMenuBorderBrush", "#D9C7A8")
                 })
        {
            if (theme == ReaderColorTheme.Sepia) Resources[key] = new SolidColorBrush(Color.Parse(colour));
            else Resources.Remove(key);
        }

        RequestedThemeVariant = theme switch
        {
            ReaderColorTheme.Dark => ThemeVariant.Dark,
            ReaderColorTheme.Light or ReaderColorTheme.Sepia => ThemeVariant.Light,
            _ => ThemeVariant.Default
        };
        ApplyTitleBar();
    }

    // The Windows title bar takes the same colour as the bar under it.
    private void ApplyTitleBar()
    {
        if (TryGetPlatformHandle()?.Handle is not { } handle) return;
        var highContrast = HighContrast.Current() is not null;
        var dark = !highContrast && ActualThemeVariant == ThemeVariant.Dark;
        Color? caption = !highContrast && (dark || _preferences.Theme == ReaderColorTheme.Sepia)
            && this.TryFindResource("OpenzaSurfaceBrush", ActualThemeVariant, out var brush) && brush is ISolidColorBrush solid
                ? solid.Color
                : null;
        Desktop.ColourTitleBar(handle, dark, caption);
    }

    private static Border Line()
    {
        var line = new Border { Height = 1, Margin = new Thickness(4, 4) };
        line.Bind(Border.BackgroundProperty, line.GetResourceObservable("OpenzaMenuBorderBrush"));
        return line;
    }

    private Button Choice(string title, Func<bool> isChosen, Func<Task> run)
    {
        var tick = new SymbolIcon { Symbol = Symbol.Checkmark, FontSize = 14, Width = 16 };
        var button = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { tick, new TextBlock { Text = title } } },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        button.Classes.Add("quiet");
        button.Classes.Add("choice");
        global::Avalonia.Automation.AutomationProperties.SetName(button, title);
        button.Click += async (_, _) =>
        {
            await run();
            UpdateReadingPanel();
        };
        _choices.Add((isChosen, tick));
        return button;
    }

    private void UpdateReadingPanel()
    {
        _textSize.Text = $"{Math.Round(_zoom * 100)}%";
        foreach (var (isChosen, tick) in _choices) tick.Opacity = isChosen() ? 1 : 0;
    }
}
