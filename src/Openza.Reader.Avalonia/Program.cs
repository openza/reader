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
        // The page is drawn by the web view; what is left is a bar and a sidebar, so the app draws them
        // without the graphics card and saves about 140 MB a window. OPENZA_READER_RENDER=gpu switches back.
        if (Environment.GetEnvironmentVariable("OPENZA_READER_RENDER") != "gpu")
            builder = builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] });
        return builder
            .WithInterFont()
            .LogToTrace();
    }
}
