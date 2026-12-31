using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Openza.Reader.Avalonia.Platform;
using Openza.Reader.Avalonia.Views;
using Openza.Reader.Models;
using Openza.Reader.Services;
using Openza.Reader.Settings;

namespace Openza.Reader.Avalonia;

public sealed partial class MainWindow : Window
{
    private const double SidebarBreakpoint = 900;
    private static readonly string PageScript = ReadPageFile("page.js");
    private static readonly string PageStyle = ReadPageFile("page.css");

    private readonly MarkdownRenderer _renderer = new();
    private readonly HtmlShellBuilder _shell = new();
    private readonly TempHtmlDocumentStore _pages = new(Desktop.CacheFolder);
    private readonly ReaderSettingsStore _store = new(Desktop.SettingValues());
    private readonly DispatcherTimer _reloadTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private ReaderPreferences _preferences;
    private ReaderViewMode _view;

    private string? _file;
    // The file whose text is on screen. _file runs ahead of it while another one is being read.
    private string? _shownFile;
    private Uri? _pageUri;
    private int _pageVersion;
    private bool _pageReady;
    private double? _restoreScroll;
    private FileSystemWatcher? _watcher;
    private double _zoom = 1.0;
    private bool _compensateGtkScaling;
    private bool _focus;
    private bool? _sidebarChoice;
    private bool _sidebarForced;
    private string? _stats;
    private WindowState _stateBeforeFocus = WindowState.Maximized;
    private bool _fillingLists;

    public MainWindow() : this([]) { }

    public MainWindow(IReadOnlyList<string> files)
    {
        InitializeComponent();
        _preferences = _store.Load();
        _view = _preferences.ViewMode;
        _sidebarChoice = _store.LoadSidebarOpen();
        BuildCommandBar();
        ApplyReadingColours();

        // Reader is tested against WebKitGTK; do not fall back to WPE WebKit.
        if (OperatingSystem.IsLinux()) Web.AdapterPreference = [WebViewAdapterType.WebKitGtk];
        Web.EnvironmentRequested += OnWebEnvironment;
        Web.NavigationStarted += OnNavigating;
        Web.NavigationCompleted += OnNavigated;
        // A file dropped on the page asks for a new window on Windows.
        Web.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (!TryQueueLocalFile(e.Request)) OpenOutside(e.Request);
        };
        Web.WebMessageReceived += async (_, e) => await OnPageKeyAsync(e.Body);

        Empty.OpenRequested += async (_, _) => await PickFileAsync();
        Empty.FileRequested += async path => await OpenFileAsync(path);
        Empty.ClearRequested += (_, _) => ClearRecent();
        Recent.SelectionChanged += async (_, _) =>
        {
            if (!_fillingLists && Recent.SelectedItem is RecentFile recent) await OpenFileAsync(recent.Path);
        };
        Contents.SelectionChanged += async (_, _) =>
        {
            if (!_fillingLists && Contents.SelectedItem is ContentsEntry entry) await ScrollToAsync(entry.Id);
        };
        SettingsButton.Click += (_, _) => ShowSettings();
        AboutButton.Click += (_, _) => ShowAbout();
        FindNext.Click += async (_, _) => await FindAsync(1);
        FindPrevious.Click += async (_, _) => await FindAsync(-1);
        FindClose.Click += async (_, _) => await CloseFindAsync();
        FindBox.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await FindAsync(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
        };
        ExitFocusButton.Click += (_, _) => SetFocusMode(false);
        MessageClose.Click += (_, _) => MessageBar.IsVisible = false;
        MessageAction.Click += (_, _) => Desktop.Open("https://developer.microsoft.com/microsoft-edge/webview2/");

        AddHandler(KeyDownEvent, OnKeys, RoutingStrategies.Tunnel);
        // Listen even when the web view has already dealt with the event: a dropped file is ours.
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (DroppedMarkdown(e) is null) return;
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            var paths = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).Where(IsMarkdown).ToList();
            if (paths is not { Count: > 0 }) return;
            e.Handled = true;
            foreach (var path in paths) QueueOpen(path!);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        // On Linux the page is drawn by a part inside the web view that does not inherit "accepts drops",
        // so a file dragged over the page is refused unless it is told here.
        Web.LayoutUpdated += (_, _) => AllowDropOnPage();
        SizeChanged += (_, e) =>
        {
            // Shrinking past the narrow width hides the sidebar again, even if it was asked for while wide.
            if (e.PreviousSize.Width >= SidebarBreakpoint && e.NewSize.Width < SidebarBreakpoint) _sidebarForced = false;
            UpdateSidebar();
        };
        ScalingChanged += async (_, _) => await ApplyZoomAsync();
        ActualThemeVariantChanged += async (_, _) =>
        {
            ApplyTitleBar();
            await ReloadAsync();
        };
        _reloadTimer.Tick += async (_, _) => { _reloadTimer.Stop(); await OnFileChangedAsync(); };
        Closed += (_, _) => _watcher?.Dispose();
        Opened += async (_, _) =>
        {
            ApplyTitleBar();
            if (!Desktop.HasWebView2())
                ShowMessage("Install or repair Microsoft Edge WebView2 Runtime to show the preview.", offerWebView: true);
            if ((files.FirstOrDefault(f => IsMarkdown(f) && File.Exists(f)) ?? files.FirstOrDefault(IsMarkdown)) is { } first) await OpenFileAsync(Path.GetFullPath(first));
        };

        SetUpFeeds();
        RefreshRecent();
        ShowDocument();
    }

    private sealed record ContentsEntry(string Id, string Title, int Level)
    {
        public Thickness Indent => new(Math.Max(0, Level - 1) * 14, 0, 0, 0);
    }

    private void AllowDropOnPage()
    {
        if (!OperatingSystem.IsLinux()) return;
        foreach (var part in Web.GetVisualDescendants().OfType<Interactive>())
            if (!DragDrop.GetAllowDrop(part)) DragDrop.SetAllowDrop(part, true);
    }

    private readonly List<string> _dropped = [];

    // Files dropped together arrive one by one from the web view, so they are gathered for a moment:
    // the first opens here and each other one in its own window, as when opened from Explorer.
    private void QueueOpen(string path)
    {
        _dropped.Add(path);
        if (_dropped.Count > 1) return;
        DispatcherTimer.RunOnce(async () =>
        {
            var paths = _dropped.Distinct().ToList();
            _dropped.Clear();
            await OpenFileAsync(paths[0]);
            foreach (var other in paths.Skip(1)) new MainWindow([other]).Show();
        }, TimeSpan.FromMilliseconds(250));
    }

    // Links written in a document to other files are blocked before this; never follow one to a network share.
    private bool TryQueueLocalFile(Uri? uri)
    {
        if (uri is not { IsFile: true, IsUnc: false } || !IsMarkdown(uri.LocalPath) || !File.Exists(uri.LocalPath)) return false;
        QueueOpen(uri.LocalPath);
        return true;
    }

    private static string? DroppedMarkdown(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).FirstOrDefault(IsMarkdown);

    internal static bool IsMarkdown(string? path) =>
        path is not null && Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown";

    private static string ReadPageFile(string name)
    {
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private async Task PickFileAsync()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Markdown file",
            FileTypeFilter = [new FilePickerFileType("Markdown") { Patterns = ["*.md", "*.markdown"] }]
        });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is { } path) await OpenFileAsync(path);
    }

    private async Task OpenFileAsync(string path)
    {
        if (!File.Exists(path) || !IsMarkdown(path))
        {
            ShowMessage("The selected Markdown file no longer exists.");
            return;
        }

        MessageBar.IsVisible = false;
        var request = ++_openRequest;
        await CloseFindAsync();
        if (request != _openRequest) return;
        var (feed, article) = (_feed, _article);
        LeaveFeeds();
        _file = path;
        _view = _preferences.ViewMode;
        ClosePage();
        var shown = await RenderAsync(keepScroll: false);
        if (shown == false && feed is not null) await ReturnToFeedsAsync(feed, article);
        // False or null: it could not be read, or something newer took over and finishes the job.
        if (shown != true || _file != path) return;
        _store.AddRecentFile(path);
        RefreshRecent();
    }

    private int _renderRequest;

    // Null when a newer request took over before this one finished.
    private async Task<bool?> RenderAsync(bool keepScroll)
    {
        if (_file is not { } file) return false;
        // Reading takes a moment; only the newest request may put its result on screen.
        var request = ++_renderRequest;
        try
        {
            var scroll = keepScroll ? await ReadScrollAsync() : null;
            var markdown = await File.ReadAllTextAsync(file);
            var result = _renderer.Render(markdown, file, _preferences.AllowRemoteImages);
            _stats = _preferences.ShowDocumentStats ? Describe(result.Stats) : null;
            var html = _shell.Build(result, Path.GetFileName(file), PageTheme(), _preferences.AllowRemoteImages, PageScript,
                PageStyle, _stats);
            var uri = await _pages.WriteAsync(file, html);
            if (request != _renderRequest || file != _file) return null;

            if (file != _shownFile)
            {
                // Watched and remembered only once it is really on screen.
                _shownFile = file;
                Watch(file);
                _store.AddRecentFile(file);
                RefreshRecent();
            }
            RawText.Text = markdown;
            Title = $"{Path.GetFileName(file)} - Openza Reader";
            _fillingLists = true;
            Contents.ItemsSource = result.TocItems.Select(i => new ContentsEntry(i.Id, i.Title, i.Level)).ToList();
            _fillingLists = false;

            _restoreScroll = scroll;
            _pageReady = false;
            // The file name stays the same, so a new query makes the web view load it again.
            _pageUri = new UriBuilder(uri) { Query = "v=" + ++_pageVersion }.Uri;
            ShowDocument();
            Web.Navigate(_pageUri);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (request != _renderRequest) return null;
            // Keep what is on screen.
            _file = _shownFile;
            ShowDocument();
            ShowMessage("The document could not be opened.");
            return false;
        }
    }

    private static string Describe(DocumentStats stats) => string.Join(" · ",
        stats.WordCount == 1 ? "1 word" : $"{stats.WordCount:N0} words",
        $"{stats.EstimatedReadMinutes} min read",
        stats.HeadingCount == 1 ? "1 heading" : $"{stats.HeadingCount:N0} headings");

    private string PageTheme() => _preferences.Theme switch
    {
        ReaderColorTheme.Light => "light",
        ReaderColorTheme.Dark => "dark",
        ReaderColorTheme.Sepia => "sepia",
        _ => ActualThemeVariant == ThemeVariant.Dark ? "dark" : "light"
    };

    // Which of the three areas is on screen, and what the header offers for it.
    private void ShowDocument()
    {
        var page = Page.IsVisible;
        var feeds = _feed is not null;
        var open = (feeds ? _article is not null : _file is not null) && !page;
        if (feeds && !page) DocumentName.Text = "";
        else if (open) DocumentName.Text = Path.GetFileName(_file);
        DocumentHost.IsVisible = open;
        Empty.IsVisible = !feeds && _file is null && !page;
        ChooseArticle.IsVisible = feeds && _article is null && !page;
        ListPane.IsVisible = feeds && !page && !_focus;
        // The list has its own sidebar button.
        LeftCommands.IsVisible = !ListPane.IsVisible;
        // Remembering the view is for files; an article is always the page.
        var view = feeds ? ReaderViewMode.Preview : _view;
        if (!feeds && _file is null && !page)
        {
            DocumentName.Text = "";
            Title = "Openza Reader";
        }

        // The word count sits above the text on the page; the raw view has no page, so it goes in the bar.
        Stats.Text = _stats;
        Stats.IsVisible = open && view == ReaderViewMode.Raw;

        var raw = view is ReaderViewMode.Raw or ReaderViewMode.SideBySide;
        var preview = view is ReaderViewMode.Preview or ReaderViewMode.SideBySide;
        RawText.IsVisible = raw;
        Web.IsVisible = open && preview;
        Splitter.IsVisible = raw && preview;
        DocumentHost.ColumnDefinitions[0].Width = raw ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        DocumentHost.ColumnDefinitions[2].Width = preview ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        UpdateCommandBar();
        ContentsLabel.IsVisible = Contents.IsVisible = open && preview && Contents.ItemCount > 0;
        SideLists.RowDefinitions[2].Height = Contents.IsVisible ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        SideLists.RowDefinitions[5].Height = Contents.IsVisible ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        if (!open || !preview) FindBar.IsVisible = false;
        UpdateSidebar();
    }

    private void UpdateSidebar()
    {
        // A narrow window gives the room to the text unless the sidebar is asked for.
        // Until the sidebar button is first used, it opens by itself for a file with headings,
        // as the first Store version did. After that it stays as it was left.
        // Feeds live in it, so it is also open on the start screen and beside them.
        var wanted = _sidebarChoice ?? (_feed is not null || _file is null
            || DocumentHost.IsVisible && _view != ReaderViewMode.Raw && Contents.ItemCount > 0);
        Sidebar.IsVisible = !_focus && wanted && (_sidebarForced || Bounds.Width == 0 || Bounds.Width >= SidebarBreakpoint);
    }

    private void ToggleSidebar()
    {
        _sidebarForced = !Sidebar.IsVisible;
        _sidebarChoice = _sidebarForced;
        _store.SaveSidebarOpen(_sidebarForced);
        SetFocusMode(false);
        UpdateSidebar();
    }

    private void SetView(ReaderViewMode view)
    {
        _view = view;
        ShowDocument();
    }

    private void RefreshRecent()
    {
        var files = _store.LoadRecentFiles().Select(p => new RecentFile(p)).ToList();
        _fillingLists = true;
        Recent.ItemsSource = files;
        _fillingLists = false;
        RecentLabel.IsVisible = Recent.IsVisible = files.Count > 0;
        Empty.SetRecent(files);
    }

    private void ClearRecent()
    {
        _store.ClearRecentFiles();
        RefreshRecent();
    }

    private void ShowSettings()
    {
        // Another window may have changed something since this one read the settings.
        var saved = _store.Load();
        (_preferences.ViewMode, _preferences.Theme, _preferences.AllowRemoteImages, _preferences.ShowDocumentStats) =
            (saved.ViewMode, saved.Theme, saved.AllowRemoteImages, saved.ShowDocumentStats);
        var view = new SettingsView(_preferences, _store.LoadRecentFiles().Count);
        view.Changed += async () =>
        {
            _store.Save(_preferences);
            ApplyReadingColours();
            await ReloadAsync();
        };
        view.ClearRequested += ClearRecent;
        ShowPage("Settings", view);
    }

    private void ShowAbout() => ShowPage("About", new AboutView(Desktop.Version, url => Desktop.Open(url)));

    private void ShowPage(string name, Control content)
    {
        SetFocusMode(false);
        PageContent.Content = content;
        Page.IsVisible = true;
        ShowDocument();
        DocumentName.Text = name;
    }

    private void ClosePage()
    {
        if (!Page.IsVisible) return;
        Page.IsVisible = false;
        PageContent.Content = null;
        DocumentName.Text = _file is null ? "" : Path.GetFileName(_file);
        ShowDocument();
    }

    // ----- the page -----

    private async Task<string?> RunAsync(string script)
    {
        if (!_pageReady) return null;
        try { return await Web.InvokeScript(script); }
        catch (InvalidOperationException) { _pageReady = false; return null; }
    }

    // Script results arrive as JSON text on some engines and as the bare value on others.
    private static string? Text(string? value)
    {
        if (string.IsNullOrEmpty(value) || value[0] != '"') return value;
        try { return JsonSerializer.Deserialize<string>(value); }
        catch (JsonException) { return value; }
    }

    private async Task<double?> ReadScrollAsync()
    {
        var value = Text(await RunAsync("String(window.scrollY / Math.max(1, document.documentElement.scrollHeight - window.innerHeight))"));
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio) ? ratio : null;
    }

    private Task ScrollToAsync(string id) => RunAsync(
        $"(function(){{var e=document.getElementById({JsonSerializer.Serialize(id)});if(e)e.scrollIntoView({{block:'start'}});}})()");

    private void OnNavigating(object? sender, WebViewNavigationStartingEventArgs e)
    {
        var uri = e.Request;
        if (uri is null || uri.Scheme == "about") return;
        if (_pageUri is not null && uri.IsFile && string.Equals(uri.LocalPath, _pageUri.LocalPath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return;
        e.Cancel = true;
        // Nothing in a web article may open a file on this computer.
        if (_feed is null && TryQueueLocalFile(uri)) return;

        OpenOutside(uri);
    }

    private async void OnNavigated(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        _pageReady = e.IsSuccess;
        if (!e.IsSuccess) return;
        await ApplyZoomAsync();
        if (_restoreScroll is { } ratio)
        {
            _restoreScroll = null;
            await RunAsync($"window.scrollTo(0, Math.max(0, document.documentElement.scrollHeight - window.innerHeight) * {ratio.ToString(CultureInfo.InvariantCulture)})");
        }
    }

    private void OpenOutside(Uri? uri)
    {
        if (uri?.Scheme is "http" or "https" or "mailto" && !Desktop.Open(uri.AbsoluteUri))
            ShowMessage("The link could not be opened.");
    }

    private void OnWebEnvironment(object? sender, WebViewEnvironmentRequestedEventArgs e)
    {
        if (e is WindowsWebView2EnvironmentRequestedEventArgs windows)
        {
            // The installed app's own folder is read-only, so the web view keeps its data with the cache.
            windows.UserDataFolder = Path.Combine(Desktop.CacheFolder, "WebView2");
        }
        else if (e is GtkWebViewEnvironmentRequestedEventArgs gtk)
        {
            // Keep WebKitGTK inside Avalonia's own drawing; its child window can cover the toolbar.
            var native = Environment.GetEnvironmentVariable("OPENZA_READER_WEBVIEW_HOSTING") == "native";
            _compensateGtkScaling = !native;
            gtk.ExperimentalOffscreen = !native;
            gtk.EphemeralDataManager = true;
            gtk.DisableCache = true;
        }
    }

    // ----- commands -----

    private async Task ReloadAsync()
    {
        if (_feed is not null) { await RenderArticleAsync(keepScroll: true); return; }
        if (_file is null) return;
        if (!File.Exists(_file)) { ShowMessage("The current file no longer exists."); return; }
        await RenderAsync(keepScroll: true);
    }

    private async Task CopyAsync()
    {
        // Only the page asks for this; the raw text copies by itself.
        var text = Text(await RunAsync("window.getSelection().toString()"));
        if (!string.IsNullOrEmpty(text) && Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
    }

    private async Task OpenInEditorAsync()
    {
        if (_file is null) return;
        if (!await Desktop.OpenInEditorAsync(_file, TryGetPlatformHandle()?.Handle ?? IntPtr.Zero))
            ShowMessage("No app could be opened for this Markdown file.");
    }

    private async Task ZoomAsync(double step)
    {
        _zoom = Math.Clamp(_zoom + step, 0.5, 2.5);
        RawText.FontSize = 14 * _zoom;
        await ApplyZoomAsync();
        UpdateReadingPanel();
    }

    private async Task ApplyZoomAsync()
    {
        // The offscreen GTK surface is sized in physical pixels, so match the window's scale there.
        var zoom = _zoom * (_compensateGtkScaling ? RenderScaling : 1.0);
        await RunAsync($"document.documentElement.style.zoom = '{zoom.ToString(CultureInfo.InvariantCulture)}'");
    }

    private void ShowFind()
    {
        if (!DocumentHost.IsVisible) return;
        if (_view == ReaderViewMode.Raw && _feed is null) FindCount.Text = "";
        FindBar.IsVisible = true;
        // On Windows the web view holds the keyboard until the window takes it back, and the box
        // cannot take the cursor until the bar has been laid out.
        Desktop.FocusWindow(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);
        Dispatcher.UIThread.Post(() =>
        {
            FindBox.Focus();
            FindBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    private async Task FindAsync(int step)
    {
        var query = FindBox.Text ?? "";
        if (query.Length == 0) return;
        if (_view == ReaderViewMode.Raw && _feed is null)
        {
            FindInRaw(query, step);
            return;
        }

        var found = Text(await RunAsync($"window.openzaFind({JsonSerializer.Serialize(query)}, {step})"));
        FindCount.Text = found == "0/0" ? "No match" : found?.Replace("/", " of ") ?? "";
    }

    private void FindInRaw(string query, int step)
    {
        var text = RawText.Text ?? "";
        var found = new List<int>();
        for (var i = text.IndexOf(query, StringComparison.OrdinalIgnoreCase); i >= 0;
             i = text.IndexOf(query, i + query.Length, StringComparison.OrdinalIgnoreCase))
            found.Add(i);
        if (found.Count == 0) { FindCount.Text = "No match"; return; }
        var from = RawText.SelectionStart;
        var index = step > 0 ? found.FindIndex(i => i > from || i == from && RawText.SelectionEnd == from)
            : found.FindLastIndex(i => i < from);
        if (index < 0) index = step > 0 ? 0 : found.Count - 1;
        RawText.CaretIndex = found[index];
        RawText.SelectionStart = found[index];
        RawText.SelectionEnd = found[index] + query.Length;
        FindCount.Text = $"{index + 1} of {found.Count}";
    }

    private async Task CloseFindAsync()
    {
        FindBar.IsVisible = false;
        FindCount.Text = "";
        await RunAsync("window.openzaFindClear()");
    }

    private void SetFocusMode(bool on)
    {
        if (_focus == on || on && !DocumentHost.IsVisible) return;
        _focus = on;
        Header.IsVisible = !on;
        ExitFocusButton.IsVisible = on;
        if (on)
        {
            _stateBeforeFocus = WindowState;
            WindowState = WindowState.FullScreen;
        }
        else
        {
            WindowState = _stateBeforeFocus;
        }

        ListPane.IsVisible = _feed is not null && !Page.IsVisible && !on;
        LeftCommands.IsVisible = !ListPane.IsVisible;
        UpdateSidebar();
    }

    private async void OnKeys(object? sender, KeyEventArgs e)
    {
        var command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var key = e.Key switch
        {
            Key.F11 => "focus",
            Key.Escape when _focus || FindBar.IsVisible || Page.IsVisible => "escape",
            Key.F when command => "find",
            Key.O when command => "open",
            Key.B when command => "sidebar",
            Key.E when command => "editor",
            Key.OemPlus or Key.Add when command => "zoom-in",
            Key.OemMinus or Key.Subtract when command => "zoom-out",
            _ => null
        };
        if (key is null) return;
        e.Handled = true;
        await OnPageKeyAsync(key);
    }

    private async Task OnPageKeyAsync(string? key)
    {
        if (key?.StartsWith("section:", StringComparison.Ordinal) == true)
        {
            _fillingLists = true;
            Contents.SelectedItem = Contents.Items.OfType<ContentsEntry>().FirstOrDefault(e => e.Id == key["section:".Length..]);
            _fillingLists = false;
            return;
        }

        switch (key)
        {
            case "focus": SetFocusMode(!_focus); break;
            case "escape" when FindBar.IsVisible: await CloseFindAsync(); break;
            case "escape" when _focus: SetFocusMode(false); break;
            case "escape": ClosePage(); break;
            case "find": ShowFind(); break;
            case "open": await PickFileAsync(); break;
            case "sidebar": ToggleSidebar(); break;
            case "editor": await OpenInEditorAsync(); break;
            case "copy": await CopyAsync(); break;
            case "zoom-in": await ZoomAsync(0.1); break;
            case "zoom-out": await ZoomAsync(-0.1); break;
        }
    }

    // ----- the file on disk -----

    private void Watch(string path)
    {
        _watcher?.Dispose();
        try
        {
            _watcher = new FileSystemWatcher(Path.GetDirectoryName(path)!, Path.GetFileName(path))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName
            };
            FileSystemEventHandler changed = (_, _) => Dispatcher.UIThread.Post(() => { _reloadTimer.Stop(); _reloadTimer.Start(); });
            _watcher.Changed += changed;
            _watcher.Created += changed;
            _watcher.Deleted += changed;
            _watcher.Renamed += (s, e) => changed(s, e);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception exception) when (exception is IOException or ArgumentException)
        {
            // Some network and cloud folders cannot be watched; Reload still works.
        }
    }

    private async Task OnFileChangedAsync()
    {
        if (_file is null) return;
        if (File.Exists(_file))
        {
            MessageBar.IsVisible = false;
            await RenderAsync(keepScroll: true);
            return;
        }

        // Looked at only after a pause: many editors save by replacing the file.
        _file = _shownFile = null;
        _fillingLists = true;
        Contents.ItemsSource = null;
        _fillingLists = false;
        RefreshRecent();
        ShowDocument();
        ShowMessage("The current file was deleted outside Openza Reader.");
    }

    private void ShowMessage(string text, bool offerWebView = false)
    {
        MessageText.Text = text;
        MessageAction.IsVisible = offerWebView;
        MessageBar.IsVisible = true;
    }
}
