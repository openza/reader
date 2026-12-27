using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Openza.Reader.Avalonia;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        ApplyTheme();
        if (PlatformSettings is { } settings)
            settings.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(ApplyTheme);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var files = desktop.Args ?? [];
            desktop.MainWindow = new MainWindow(files);
            // Several files opened at once each get their own window.
            foreach (var extra in files.Where(File.Exists).Skip(1))
                new MainWindow([extra]).Show();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void ApplyTheme()
    {
        if (HighContrast.Current() is { } colors)
        {
            var variant = HighContrast.Variant(colors);
            Resources.ThemeDictionaries[variant] = HighContrast.CreateResources(colors);
            RequestedThemeVariant = variant;
            return;
        }

        // The variable is for pictures and checks; normally the app follows the system.
        RequestedThemeVariant = Environment.GetEnvironmentVariable("OPENZA_READER_APP_THEME") switch
        {
            "light" => ThemeVariant.Light,
            "dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }
}
