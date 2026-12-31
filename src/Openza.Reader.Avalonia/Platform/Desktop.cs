using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Openza.Reader.Settings;

namespace Openza.Reader.Avalonia.Platform;

/// <summary>What differs between the installed Windows package and other builds.</summary>
internal static class Desktop
{
    private static readonly string DataFolder = Environment.GetEnvironmentVariable("OPENZA_READER_DATA_DIR") is { Length: > 0 } custom
        ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.Create), "Openza", "Reader");

    // One copy for every window of this process, so a second window does not write over the first.
    private static ISettingValues? _values;

    public static ISettingValues SettingValues() => _values ??= CreateSettingValues();

    /// <summary>Gives the keyboard back to the app's window after the web view has had it.</summary>
    public static void FocusWindow(IntPtr window)
    {
        if (OperatingSystem.IsWindows() && window != IntPtr.Zero) SetFocus(window);
    }

    public static void ColourTitleBar(IntPtr window, bool dark, global::Avalonia.Media.Color? caption)
    {
        if (!OperatingSystem.IsWindows() || window == IntPtr.Zero) return;
        const int UseImmersiveDarkMode = 20, CaptionColour = 35, SystemDefault = -1;
        var on = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(window, UseImmersiveDarkMode, ref on, sizeof(int));
        // Windows 11 only; Windows 10 answers with an error and keeps its own colour.
        var colour = caption is { } c ? c.R | c.G << 8 | c.B << 16 : SystemDefault;
        _ = DwmSetWindowAttribute(window, CaptionColour, ref colour, sizeof(int));
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr window);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private static ISettingValues CreateSettingValues()
    {
#if WINDOWS
        // The installed package keeps the same settings the first Store version wrote.
        if (IsPackaged) return new PackageValues();
#endif
        return new JsonSettingValues(Path.Combine(DataFolder, "settings.json"));
    }

    /// <summary>Where rendered pages are written. Inside the package's own cache when installed.</summary>
    public static string CacheFolder
    {
        get
        {
#if WINDOWS
            if (IsPackaged) return Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path;
#endif
            return DataFolder;
        }
    }

    /// <summary>Where feeds and their articles are kept. Not the cache: they must last.</summary>
    public static string LibraryFolder
    {
        get
        {
#if WINDOWS
            if (IsPackaged) return Windows.Storage.ApplicationData.Current.LocalFolder.Path;
#endif
            return DataFolder;
        }
    }

    public static string Version
    {
        get
        {
#if WINDOWS
            if (IsPackaged)
            {
                var v = Windows.ApplicationModel.Package.Current.Id.Version;
                return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
            }
#endif
            return Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";
        }
    }

    /// <summary>Windows needs the WebView2 runtime to draw the page. True elsewhere.</summary>
    public static bool HasWebView2()
    {
#if WINDOWS
        const string Client = @"Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        return new[]
        {
            Microsoft.Win32.Registry.GetValue($@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\{Client}", "pv", null),
            Microsoft.Win32.Registry.GetValue($@"HKEY_LOCAL_MACHINE\SOFTWARE\{Client}", "pv", null),
            Microsoft.Win32.Registry.GetValue($@"HKEY_CURRENT_USER\Software\{Client}", "pv", null)
        }.Any(v => v is string { Length: > 0 } version && version != "0.0.0.0");
#else
        return true;
#endif
    }

    /// <summary>Lets the person pick an app for the file: the Windows "open with" list, or the default app.</summary>
    public static async Task<bool> OpenInEditorAsync(string path, IntPtr window)
    {
#if WINDOWS
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            var options = new Windows.System.LauncherOptions { DisplayApplicationPicker = true };
            WinRT.Interop.InitializeWithWindow.Initialize(options, window);
            return await Windows.System.Launcher.LaunchFileAsync(file, options);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or System.Runtime.InteropServices.COMException)
        {
            return Open(path);
        }
#else
        await Task.CompletedTask;
        // Never hand the file itself to the shell: a Markdown file marked executable would be run.
        var opener = new ProcessStartInfo("xdg-open");
        opener.ArgumentList.Add(Path.GetFullPath(path));
        return Start(opener);
#endif
    }

    public static bool Open(string target) => Start(new ProcessStartInfo(target) { UseShellExecute = true });

    private static bool Start(ProcessStartInfo start)
    {
        try
        {
            Process.Start(start);
            return true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

#if WINDOWS
    private static readonly bool IsPackaged = DetectPackage();

    private static bool DetectPackage()
    {
        try { return Windows.ApplicationModel.Package.Current.Id is not null; }
        catch (InvalidOperationException) { return false; }
    }

    private sealed class PackageValues : ISettingValues
    {
        private readonly Windows.Storage.ApplicationDataContainer _settings = Windows.Storage.ApplicationData.Current.LocalSettings;
        public object? Get(string key) => _settings.Values.TryGetValue(key, out var value) ? value : null;
        public void Set(string key, object value) => _settings.Values[key] = value;
        public void Remove(string key) => _settings.Values.Remove(key);
    }
#endif
}
