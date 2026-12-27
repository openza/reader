using Avalonia;

namespace Openza.Reader.Avalonia;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect();
        // For measuring memory on Windows: drawing without the graphics card.
        if (Environment.GetEnvironmentVariable("OPENZA_READER_RENDER") == "software")
            builder = builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] });
        return builder
            .WithInterFont()
            .LogToTrace();
    }
}
