using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace Openza.Reader.Avalonia;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // For pictures and checks; normally the app follows the system.
        RequestedThemeVariant = Environment.GetEnvironmentVariable("OPENZA_READER_APP_THEME") switch
        {
            "light" => ThemeVariant.Light,
            "dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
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
}
