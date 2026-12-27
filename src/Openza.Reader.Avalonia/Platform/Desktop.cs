using System.Diagnostics;
using System.Reflection;
using Openza.Reader.Settings;

namespace Openza.Reader.Avalonia.Platform;

/// <summary>What differs between the installed Windows package and other builds.</summary>
internal static class Desktop
{
    private static readonly string DataFolder = Environment.GetEnvironmentVariable("OPENZA_READER_DATA_DIR") is { Length: > 0 } custom
        ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.Create), "Openza", "Reader");

    public static ISettingValues SettingValues()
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
        return Open(path);
#endif
    }

    public static bool Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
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
