using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;

namespace Openza.Reader.Avalonia;

// The system's high contrast colours for the app's own parts, as Openza Tasks does it.
// The reading page handles its own through the stylesheet.
internal sealed record HighContrastColors(Color Background, Color Foreground, Color Highlight,
    Color HighlightText, Color ButtonFace, Color ButtonText, Color DisabledText)
{
    public static HighContrastColors Read(PlatformColorValues values)
    {
        if (OperatingSystem.IsWindows())
            return new(ReadSystemColor(5), ReadSystemColor(8), ReadSystemColor(13),
                ReadSystemColor(14), ReadSystemColor(15), ReadSystemColor(18), ReadSystemColor(17));
        return ReadFallback(values);
    }

    public static HighContrastColors ReadFallback(PlatformColorValues values)
    {
        var dark = values.ThemeVariant == PlatformThemeVariant.Dark;
        var background = dark ? Colors.Black : Colors.White;
        var foreground = dark ? Colors.White : Colors.Black;
        var highlight = dark ? Colors.Yellow : Colors.Navy;
        return new(background, foreground, highlight, background, background, foreground, foreground);
    }

    private static Color ReadSystemColor(int index)
    {
        var color = GetSysColor(index);
        return Color.FromRgb((byte)color, (byte)(color >> 8), (byte)(color >> 16));
    }

    [DllImport("user32.dll")]
    private static extern uint GetSysColor(int index);
}

internal static class HighContrast
{
    private static readonly ThemeVariant Light = new("HighContrastLight", ThemeVariant.Light);
    private static readonly ThemeVariant Dark = new("HighContrastDark", ThemeVariant.Dark);

    /// <summary>The colours to use, or null when high contrast is off.</summary>
    public static HighContrastColors? Current()
    {
        var values = global::Avalonia.Application.Current?.PlatformSettings?.GetColorValues();
        // The variable is for pictures and checks.
        if (Environment.GetEnvironmentVariable("OPENZA_READER_HIGH_CONTRAST") == "1")
            return HighContrastColors.ReadFallback(new PlatformColorValues { ThemeVariant = PlatformThemeVariant.Dark });
        return values?.ContrastPreference == ColorContrastPreference.High ? HighContrastColors.Read(values) : null;
    }

    public static ThemeVariant Variant(HighContrastColors colors) =>
        colors.Background.R + colors.Background.G + colors.Background.B < 384 ? Dark : Light;

    public static ResourceDictionary CreateResources(HighContrastColors colors)
    {
        var resources = new ResourceDictionary();
        void Brushes(Color color, params string[] keys)
        {
            foreach (var key in keys) resources[key] = new SolidColorBrush(color);
        }
        Brushes(colors.Background, "OpenzaPaneBrush", "OpenzaSurfaceBrush", "OpenzaHoverBrush", "OpenzaMenuBrush",
            "OpenzaSidebarBrush", "OpenzaSidebarHoverBrush", "AcrylicBackgroundFillColorDefaultBrush");
        Brushes(colors.Foreground, "OpenzaTextBrush", "OpenzaSecondaryBrush", "OpenzaBorderBrush", "OpenzaSeparatorBrush",
            "OpenzaMenuBorderBrush", "SurfaceStrokeColorFlyout", "OpenzaSidebarTextBrush", "OpenzaSidebarLabelBrush",
            "OpenzaSidebarLineBrush");
        // The chosen row and the keyboard focus use the system's highlight colours.
        Brushes(colors.Highlight, "OpenzaSidebarSelectedBrush", "OpenzaSidebarFocusBrush");
        // The chosen article keeps its text colour, so an outline in the highlight colour marks it.
        Brushes(colors.Background, "OpenzaListSelectedBrush");
        Brushes(colors.Highlight, "OpenzaListSelectedBorderBrush");
        Brushes(colors.HighlightText, "OpenzaSidebarSelectedTextBrush");
        Brushes(colors.Highlight, "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed");
        Brushes(colors.HighlightText, "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed");

        string[] states = ["", "PointerOver", "Pressed", "Focused", "Unfocused", "FocusedPressed", "Disabled"];
        foreach (var state in states)
        {
            foreach (var control in new[] { "Button", "ToggleButton", "TextControl", "TextControlButton", "ComboBox",
                "ComboBoxItem", "ListBoxItem", "ListViewItem", "MenuFlyoutItem", "CalendarDatePicker", "DatePickerButton", "TimePickerButton" })
            {
                Brushes(colors.Background, control + "Background" + state);
                Brushes(state == "Disabled" ? colors.DisabledText : colors.Foreground, control + "Foreground" + state);
                Brushes(state == "Focused" || state == "PointerOver" ? colors.Highlight : colors.Foreground,
                    control + "BorderBrush" + state);
            }
            Brushes(colors.Foreground, "TextControlPlaceholderForeground" + state, "ComboBoxPlaceHolderForeground" + state,
                "ComboBoxDropDownGlyphForeground" + state, "CalendarDatePickerTextForeground" + state);
            foreach (var control in new[] { "ComboBoxItem", "ListBoxItem", "ListViewItem", "ToggleButton" })
            {
                foreach (var selection in new[] { "Selected", "Checked" })
                {
                    Brushes(colors.Highlight, control + "Background" + selection + state);
                    Brushes(colors.HighlightText, control + "Foreground" + selection + state);
                    Brushes(colors.Foreground, control + "BorderBrush" + selection + state);
                }
            }
            foreach (var check in new[] { "Unchecked", "Checked", "Indeterminate" })
            {
                Brushes(colors.Background, "CheckBoxBackground" + check + state);
                Brushes(colors.Foreground, "CheckBoxForeground" + check + state, "CheckBoxBorderBrush" + check + state);
                Brushes(check == "Unchecked" ? colors.Background : colors.Highlight, "CheckBoxCheckBackgroundFill" + check + state);
                Brushes(colors.Foreground, "CheckBoxCheckBackgroundStroke" + check + state);
                Brushes(colors.HighlightText, "CheckBoxCheckGlyphForeground" + check + state);
            }
            Brushes(colors.Background, "RadioButtonBackground" + state, "RadioButtonOuterEllipseFill" + state,
                "ToggleSwitchFillOff" + state, "ToggleSwitchContainerBackground" + state);
            Brushes(colors.Foreground, "RadioButtonForeground" + state, "RadioButtonBorderBrush" + state,
                "RadioButtonOuterEllipseStroke" + state, "RadioButtonOuterEllipseCheckedStroke" + state,
                "ToggleSwitchStrokeOff" + state, "ToggleSwitchStrokeOn" + state, "ToggleSwitchKnobFillOff" + state);
            Brushes(colors.Highlight, "RadioButtonOuterEllipseCheckedFill" + state, "ToggleSwitchFillOn" + state);
            Brushes(colors.HighlightText, "RadioButtonCheckGlyphFill" + state, "RadioButtonCheckGlyphStroke" + state,
                "ToggleSwitchKnobFillOn" + state);
        }
        Brushes(colors.Background, "ComboBoxDropDownBackground", "FlyoutPresenterBackground", "MenuFlyoutPresenterBackground",
            "ToolTipBackground", "SystemControlBackgroundAltHighBrush", "SystemControlPageBackgroundChromeLowBrush");
        Brushes(colors.Foreground, "ComboBoxDropDownBorderBrush", "FlyoutBorderThemeBrush", "MenuFlyoutPresenterBorderBrush",
            "ToolTipBorderBrush", "ToolTipForeground", "ToggleSwitchContentForeground", "MenuFlyoutItemKeyboardAcceleratorTextForeground");
        Brushes(colors.Highlight, "TextControlSelectionHighlightColor");
        Brushes(colors.Highlight, "HyperlinkButtonForeground", "HyperlinkButtonForegroundPointerOver", "HyperlinkButtonForegroundPressed");
                Brushes(colors.Foreground, "SystemControlForegroundBaseHighBrush", "SystemControlForegroundBaseMediumBrush",
            "SystemControlForegroundBaseMediumHighBrush", "SystemControlHighlightAltBaseHighBrush",
            "SystemControlHighlightBaseHighBrush", "SystemControlFocusVisualPrimaryBrush");
        Brushes(colors.Background, "SystemControlHighlightListLowBrush", "SystemControlHighlightListMediumBrush",
            "SystemControlHighlightListAccentLowBrush", "SystemControlHighlightListAccentMediumBrush",
            "SystemControlHighlightListAccentHighBrush", "SystemControlFocusVisualSecondaryBrush");
        Brushes(colors.DisabledText, "SystemControlDisabledBaseMediumLowBrush", "SystemControlDisabledBaseLowBrush");
        // The theme marks a focused text box with its bottom line only; keep the whole edge.
        resources["TextControlThemeBorderThicknessFocused"] = new Thickness(2);
        resources["SystemAccentColor"] = colors.Highlight;
        return resources;
    }
}
