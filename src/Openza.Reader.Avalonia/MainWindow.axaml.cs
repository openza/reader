using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Openza.Reader.Avalonia.Models;
using Openza.Reader.Avalonia.Services;
using Openza.Reader.Avalonia.Views;
using Openza.Reader.Models;
using Openza.Reader.Services;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Openza.Reader.Avalonia;

public sealed partial class MainWindow : Window
{
    private static readonly StringComparer FilePathComparer = StringComparer.Ordinal;
    private const string SettingsNotSavedMessage = "Openza Reader could not save its settings. Changes apply until you close the app.";

    private readonly MarkdownRenderer _markdownRenderer = new();
    private readonly HtmlShellBuilder _htmlShellBuilder = new();
    private readonly ReaderPreferencesStore _preferencesStore = new();
    private readonly TempHtmlDocumentStore _htmlDocumentStore;
    private ReaderPreferences _preferences;
    private string? _currentFilePath;
    private Uri? _currentHtmlUri;
    private Uri? _loadedDocumentUri;
    private MarkdownRenderResult? _currentRenderResult;
    private string _renderedHtmlBody = string.Empty;
    private string _lastSearchQuery = string.Empty;
    private int _nextSearchOccurrence;
    private long _renderVersion;
    private string? _pendingNavigationMessage;
    private ReaderViewMode _viewMode;
    private FileSystemWatcher? _fileWatcher;
    private CancellationTokenSource? _reloadDebounce;
    private double _zoomFactor = 1.0;
    private bool _compensateGtkWebViewScaling;
    private bool _webViewNavigationReady;
    private bool _isFocusMode;
    private WindowState _windowStateBeforeFocus = WindowState.Normal;
    private ReaderEmptyView? _activeRecentFilesView;
    private SettingsView? _activeSettingsView;
    private AboutView? _activeAboutView;
    private readonly IPlatformSettings? _platformSettings;

    public MainWindow()
        : this([])
    {
    }

    public MainWindow(string[] launchArguments)
    {
        InitializeComponent();
        if (OperatingSystem.IsLinux())
        {
            // Reader is tested against WebKitGTK; do not fall back to WPE WebKit.
            ReaderWebView.AdapterPreference = [WebViewAdapterType.WebKitGtk];
        }
        var cacheRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "Openza",
            "Reader");
        _htmlDocumentStore = new TempHtmlDocumentStore(cacheRoot);
        _platformSettings = this.GetPlatformSettings();
        if (_platformSettings is not null)
        {
            _platformSettings.ColorValuesChanged += OnPlatformColorValuesChanged;
        }
        _preferences = _preferencesStore.Load();
        _viewMode = _preferences.ViewMode;
        ScalingChanged += async (_, _) => await ApplyZoomAsync();
        ActualThemeVariantChanged += async (_, _) =>
        {
            if (_currentFilePath is not null)
            {
                await LoadDocumentAsync(_currentFilePath, addToRecent: false);
            }
        };
        EmptyState.OpenFileRequested += OnEmptyStateOpenFileRequested;
        EmptyState.ClearRecentFilesRequested += OnClearRecentFilesRequested;
        EmptyState.RecentFileInvoked += OnRecentFileInvoked;
        ApplyPreferences();
        RefreshRecentFiles();

        var launchFile = launchArguments.FirstOrDefault(IsMarkdownFile);
        if (launchFile is not null)
        {
            Opened += async (_, _) => await LoadDocumentAsync(Path.GetFullPath(launchFile), addToRecent: true);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _reloadDebounce?.Cancel();
        _reloadDebounce?.Dispose();
        _fileWatcher?.Dispose();
        if (_platformSettings is not null)
        {
            _platformSettings.ColorValuesChanged -= OnPlatformColorValuesChanged;
        }
        base.OnClosed(e);
    }

    private async void OnOpenClicked(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Markdown file",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Markdown")
                {
                    Patterns = ["*.md", "*.markdown"],
                    MimeTypes = ["text/markdown", "text/plain"]
                }
            ]
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path is not null)
        {
            await LoadDocumentAsync(path, addToRecent: true);
        }
    }

    private void OnRecentClicked(object? sender, RoutedEventArgs e)
    {
        var view = new ReaderEmptyView();
        view.OpenFileRequested += OnEmptyStateOpenFileRequested;
        view.ClearRecentFilesRequested += OnClearRecentFilesRequested;
        view.RecentFileInvoked += OnRecentFileInvoked;
        view.SetRecentFiles(GetRecentFileViews());
        _activeRecentFilesView = view;
        ShowWorkspace("Recent files", "Open a recent Markdown document or choose another file.", view);
    }

    private async void OnReloadClicked(object? sender, RoutedEventArgs e)
    {
        if (_currentFilePath is not null)
        {
            await LoadDocumentAsync(_currentFilePath, addToRecent: false);
        }
    }

    private void OnViewModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ViewModePicker.SelectedItem is not ComboBoxItem { Tag: string tag }
            || !Enum.TryParse<ReaderViewMode>(tag, ignoreCase: true, out var mode))
        {
            return;
        }

        _viewMode = mode;
        UpdateDocumentLayout();
    }

    private void OnTocToggled(object? sender, RoutedEventArgs e)
    {
        SetTocVisible(TocToggle.IsChecked == true);
    }

    private async void OnFindClicked(object? sender, RoutedEventArgs e)
    {
        await FindNextAsync();
    }

    private async void OnFindTextKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await FindNextAsync();
        }
    }

    private async Task FindNextAsync()
    {
        var query = FindTextBox.Text?.Trim();
        var markdown = RawMarkdown.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(query) || markdown.Length == 0)
        {
            return;
        }

        if (ReaderWebView.IsVisible && _webViewNavigationReady && _currentHtmlUri is not null)
        {
            if (_currentRenderResult is null || _currentFilePath is null)
            {
                return;
            }

            if (!string.Equals(query, _lastSearchQuery, StringComparison.OrdinalIgnoreCase))
            {
                _lastSearchQuery = query;
                _nextSearchOccurrence = 0;
            }

            var highlighted = HtmlTextHighlighter.HighlightOccurrence(
                _renderedHtmlBody,
                query,
                _nextSearchOccurrence);
            if (!highlighted.Found)
            {
                _nextSearchOccurrence = 0;
                ShowMessage($"No matches found for '{query}'.");
                return;
            }

            var highlightedResult = _currentRenderResult with { HtmlBody = highlighted.Html };
            var html = _htmlShellBuilder.Build(
                highlightedResult,
                Path.GetFileName(_currentFilePath),
                ResolveReaderTheme(),
                _preferences.AllowRemoteImages);
            Uri htmlUri;
            try
            {
                htmlUri = await _htmlDocumentStore.WriteAsync(_currentFilePath, html);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                ShowMessage("The search result could not be shown. Try again.");
                return;
            }

            _nextSearchOccurrence = highlighted.MatchIndex + 1;
            _currentHtmlUri = htmlUri;
            _pendingNavigationMessage = $"Match {highlighted.MatchIndex + 1} of {highlighted.MatchCount}.";
            ReaderWebView.Navigate(CreateVersionedDocumentUri(htmlUri, HtmlTextHighlighter.MatchElementId));
            return;
        }

        var startIndex = Math.Clamp(
            Math.Max(RawMarkdown.SelectionStart, RawMarkdown.SelectionEnd),
            0,
            markdown.Length);
        var matchIndex = markdown.IndexOf(query, startIndex, StringComparison.OrdinalIgnoreCase);
        if (matchIndex < 0 && startIndex > 0)
        {
            matchIndex = markdown.IndexOf(query, 0, StringComparison.OrdinalIgnoreCase);
        }

        if (matchIndex < 0)
        {
            ShowMessage($"No matches found for '{query}'.");
            return;
        }

        RawMarkdown.Focus();
        RawMarkdown.SelectionStart = matchIndex;
        RawMarkdown.SelectionEnd = matchIndex + query.Length;
        RawMarkdown.CaretIndex = matchIndex + query.Length;

        HideMessage();
    }

    private void OnSettingsClicked(object? sender, RoutedEventArgs e)
    {
        var view = new SettingsView();
        view.Load(_preferences);
        view.PreferencesChanged += OnWorkspacePreferencesChanged;
        view.ClearRecentFilesRequested += OnClearRecentFilesRequested;
        _activeSettingsView = view;
        ShowWorkspace("Settings", "Reader preferences and local app data.", view);
    }

    private void OnAboutClicked(object? sender, RoutedEventArgs e)
    {
        var view = new AboutView();
        view.LinkRequested += OnAboutLinkRequested;
        _activeAboutView = view;
        ShowWorkspace(
            "About Openza Reader",
            "Version, project links, license, and security information.",
            view);
    }

    private async void OnWorkspacePreferencesChanged(object? sender, ReaderPreferences updated)
    {
        updated.RecentFiles = [.. _preferences.RecentFiles];
        _preferences = updated;
        var saved = _preferencesStore.Save(_preferences);
        ApplyPreferences();
        if (_currentFilePath is not null)
        {
            await LoadDocumentAsync(_currentFilePath, addToRecent: false);
        }

        if (!saved)
        {
            ShowMessage(SettingsNotSavedMessage);
        }
    }

    private void OnAboutLinkRequested(object? sender, string uri)
    {
        TryOpenWithDesktop(uri, "The link could not be opened by the desktop.");
    }

    private async void OnZoomOutClicked(object? sender, RoutedEventArgs e)
    {
        _zoomFactor = Math.Max(0.5, _zoomFactor - 0.1);
        await ApplyZoomAsync();
    }

    private async void OnZoomInClicked(object? sender, RoutedEventArgs e)
    {
        _zoomFactor = Math.Min(2.5, _zoomFactor + 0.1);
        await ApplyZoomAsync();
    }

    private async Task ApplyZoomAsync()
    {
        if (ReaderWebView.IsVisible && _webViewNavigationReady && _currentHtmlUri is not null)
        {
            var platformScale = _compensateGtkWebViewScaling ? RenderScaling : 1.0;
            var zoom = (_zoomFactor * platformScale).ToString(CultureInfo.InvariantCulture);
            try
            {
                await ReaderWebView.InvokeScript($"document.documentElement.style.zoom = '{zoom}'");
            }
            catch (InvalidOperationException)
            {
                _webViewNavigationReady = false;
            }
        }
    }

    private async void OnCopyClicked(object? sender, RoutedEventArgs e)
    {
        var selectedText = _viewMode is ReaderViewMode.Raw
            || (_viewMode is ReaderViewMode.SideBySide && RawMarkdown.IsKeyboardFocusWithin)
            ? RawMarkdown.SelectedText
            : null;
        if (string.IsNullOrEmpty(selectedText) && ReaderWebView.IsVisible)
        {
            var scriptResult = await ReaderWebView.InvokeScript("window.getSelection().toString()");
            selectedText = NormalizeScriptString(scriptResult);
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (!string.IsNullOrEmpty(selectedText) && clipboard is not null)
        {
            await clipboard.SetTextAsync(selectedText);
        }
    }

    private void OnOpenExternalClicked(object? sender, RoutedEventArgs e)
    {
        if (_currentFilePath is null)
        {
            ShowMessage("Open a Markdown file before choosing an editor.");
            return;
        }

        TryOpenWithDesktop(_currentFilePath, "No installed application could open this Markdown file.");
    }

    private void OnFocusClicked(object? sender, RoutedEventArgs e)
    {
        SetFocusMode(FocusToggle.IsChecked == true);
    }

    private void OnExitFocusClicked(object? sender, RoutedEventArgs e)
    {
        SetFocusMode(false);
    }

    private void SetFocusMode(bool enabled)
    {
        if (_isFocusMode == enabled)
        {
            return;
        }

        _isFocusMode = enabled;
        FocusToggle.IsChecked = enabled;
        if (enabled)
        {
            HideWorkspace();
        }

        HeaderBar.IsVisible = !enabled;
        CommandBar.IsVisible = !enabled;
        MessageBar.IsVisible = !enabled && !string.IsNullOrEmpty(MessageText.Text);
        FocusExitButton.IsVisible = enabled;
        SetTocVisible(!enabled && TocToggle.IsChecked == true);

        if (enabled)
        {
            _windowStateBeforeFocus = WindowState;
            WindowState = WindowState.FullScreen;
        }
        else
        {
            WindowState = _windowStateBeforeFocus;
            SetTocVisible(TocList.ItemCount > 0 && Bounds.Width >= 900);
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            e.Handled = true;
            SetFocusMode(!_isFocusMode);
        }
        else if (e.Key == Key.Escape && _isFocusMode)
        {
            e.Handled = true;
            SetFocusMode(false);
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.F)
        {
            e.Handled = true;
            FindTextBox.Focus();
            FindTextBox.SelectAll();
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.O)
        {
            e.Handled = true;
            OnOpenClicked(this, new RoutedEventArgs());
        }
    }

    private void OnTocTapped(object? sender, TappedEventArgs e)
    {
        NavigateToTocSelection();
    }

    private void OnTocKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            NavigateToTocSelection();
        }
    }

    private async void NavigateToTocSelection()
    {
        if (TocList.SelectedItem is not TocItemView item
            || !ReaderWebView.IsVisible
            || !_webViewNavigationReady
            || _currentHtmlUri is null)
        {
            return;
        }

        // Scroll inside the loaded page instead of navigating to a fragment URL.
        // Fragment navigation reloads nothing, so WebKitGTK may never report completion.
        var id = JsonSerializer.Serialize(item.Id);
        try
        {
            await ReaderWebView.InvokeScript(
                $"(function(){{var e=document.getElementById({id});if(e){{e.scrollIntoView({{block:'start'}});}}}})()");
        }
        catch (InvalidOperationException)
        {
            _webViewNavigationReady = false;
        }
    }

    private void OnWebViewEnvironmentRequested(object? sender, WebViewEnvironmentRequestedEventArgs e)
    {
        if (OperatingSystem.IsLinux() && e is GtkWebViewEnvironmentRequestedEventArgs gtkEnvironment)
        {
            // GTK sizes the offscreen browser surface in physical pixels while Avalonia
            // composes that bitmap in logical pixels. Match CSS sizing to the window scale.
            var useNativeHosting = string.Equals(
                Environment.GetEnvironmentVariable("OPENZA_READER_WEBVIEW_HOSTING"),
                "native",
                StringComparison.OrdinalIgnoreCase);
            _compensateGtkWebViewScaling = !useNativeHosting;
            // Keep WebKitGTK inside Avalonia's composition tree. The native X11 child-window
            // backend can be positioned over the toolbar under Wayland/XWayland and consume
            // pointer input intended for the reader controls.
            gtkEnvironment.ExperimentalOffscreen = !useNativeHosting;
            gtkEnvironment.EphemeralDataManager = true;
            gtkEnvironment.DisableCache = true;
        }
    }

    private void OnWebViewNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        var uri = e.Request;
        if (uri is not null && !IsCurrentGeneratedDocument(uri))
        {
            e.Cancel = true;
            if (uri.Scheme is "http" or "https" or "mailto")
            {
                TryOpenWithDesktop(uri.AbsoluteUri, "The link could not be opened by the desktop.");
            }

            return;
        }

        if (IsSameDocumentNavigation(uri))
        {
            // In-page anchor links keep the loaded page; it stays ready for zoom and search.
            return;
        }

        _webViewNavigationReady = false;
        ShowMessage("Rendering document…");

        _loadedDocumentUri = uri;
    }

    private bool IsSameDocumentNavigation(Uri? uri) =>
        uri is not null
        && _loadedDocumentUri is not null
        && !string.IsNullOrEmpty(uri.Fragment)
        && string.Equals(
            uri.GetLeftPart(UriPartial.Query),
            _loadedDocumentUri.GetLeftPart(UriPartial.Query),
            StringComparison.Ordinal);

    private void OnWebViewNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            _webViewNavigationReady = false;
            ShowMessage("The Markdown preview could not be rendered by the system WebView.");
            return;
        }

        _webViewNavigationReady = true;
        if (_pendingNavigationMessage is { } message)
        {
            _pendingNavigationMessage = null;
            ShowMessage(message);
        }
        else
        {
            HideMessage();
        }
        _ = ApplyZoomAsync();
    }

    private void OnWebViewNewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        var uri = e.Request;
        if (uri?.Scheme is "http" or "https" or "mailto")
        {
            TryOpenWithDesktop(uri.AbsoluteUri, "The link could not be opened by the desktop.");
        }
    }

    private async void OnFilesDropped(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles();
        var path = files?.Select(file => file.TryGetLocalPath()).FirstOrDefault(IsMarkdownFile);
        if (path is not null)
        {
            await LoadDocumentAsync(path, addToRecent: true);
        }
    }

    private async Task LoadDocumentAsync(string path, bool addToRecent)
    {
        try
        {
            if (!File.Exists(path) || !IsMarkdownFile(path))
            {
                ShowMessage("Choose an existing .md or .markdown file.");
                return;
            }

            var markdown = await File.ReadAllTextAsync(path);
            var result = _markdownRenderer.Render(markdown, path, _preferences.AllowRemoteImages);
            var readerTheme = ResolveReaderTheme();
            var html = _htmlShellBuilder.Build(result, Path.GetFileName(path), readerTheme, _preferences.AllowRemoteImages);
            var htmlUri = await _htmlDocumentStore.WriteAsync(path, html);

            _currentFilePath = path;
            _currentHtmlUri = htmlUri;
            _currentRenderResult = result;
            _renderedHtmlBody = result.HtmlBody;
            _lastSearchQuery = string.Empty;
            _nextSearchOccurrence = 0;
            _pendingNavigationMessage = null;
            if (addToRecent)
            {
                HideWorkspace();
                _viewMode = _preferences.ViewMode;
                SelectTag(ViewModePicker, _viewMode.ToString());
            }
            RawMarkdown.Text = markdown;
            _webViewNavigationReady = false;
            // The cache path is the same for every render of this file, so navigate to a
            // versioned URI; setting Source to an equal value would not reload the preview.
            _loadedDocumentUri = null;
            ReaderWebView.Navigate(CreateVersionedDocumentUri(htmlUri));
            var windowTitle = $"{Path.GetFileName(path)} - Openza Reader";
            DocumentTitle.Text = windowTitle;
            Title = windowTitle;
            DocumentStatsText.Text = _preferences.ShowDocumentStats
                ? FormatDocumentStats(result.Stats.WordCount, result.Stats.EstimatedReadMinutes, result.Stats.HeadingCount)
                : string.Empty;
            TocList.ItemsSource = result.TocItems.Select(item => new TocItemView(item.Id, item.Title, item.Level)).ToList();
            TocToggle.IsEnabled = result.TocItems.Count > 0;
            // Keep the native document surface hidden while Settings, About or Recent is open;
            // HideWorkspace restores it.
            DocumentHost.IsVisible = !PageWorkspace.IsVisible;
            EmptyState.IsVisible = false;
            UpdateDocumentLayout();
            SetTocVisible(result.TocItems.Count > 0 && Bounds.Width >= 900);
            ConfigureFileWatcher(path);

            if (addToRecent)
            {
                if (!_preferencesStore.AddRecentFile(_preferences, path))
                {
                    ShowMessage(SettingsNotSavedMessage);
                }
                RefreshRecentFiles();
            }
        }
        catch (UnauthorizedAccessException)
        {
            ShowMessage("Openza Reader does not have permission to read that file.");
        }
        catch (IOException exception)
        {
            ShowMessage($"The document could not be opened: {exception.Message}");
        }
    }

    private void ConfigureFileWatcher(string path)
    {
        _fileWatcher?.Dispose();
        _fileWatcher = new FileSystemWatcher(Path.GetDirectoryName(path)!, Path.GetFileName(path))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true
        };
        _fileWatcher.Changed += OnWatchedFileChanged;
        _fileWatcher.Created += OnWatchedFileChanged;
        _fileWatcher.Renamed += OnWatchedFileChanged;
        _fileWatcher.Deleted += OnWatchedFileChanged;
    }

    private void OnWatchedFileChanged(object sender, FileSystemEventArgs e)
    {
        _reloadDebounce?.Cancel();
        _reloadDebounce?.Dispose();
        var debounce = _reloadDebounce = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(350, debounce.Token);
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (_currentFilePath is not null)
                    {
                        await LoadDocumentAsync(_currentFilePath, addToRecent: false);
                    }
                });
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private void UpdateDocumentLayout()
    {
        if (!DocumentHost.IsVisible)
        {
            return;
        }

        var showRaw = _viewMode is ReaderViewMode.Raw or ReaderViewMode.SideBySide;
        var showPreview = _viewMode is ReaderViewMode.Preview or ReaderViewMode.SideBySide;
        RawMarkdown.IsVisible = showRaw;
        ReaderWebView.IsVisible = showPreview;
        DocumentSplitter.IsVisible = _viewMode == ReaderViewMode.SideBySide;
        DocumentHost.ColumnDefinitions[0].Width = showRaw ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        DocumentHost.ColumnDefinitions[1].Width = DocumentSplitter.IsVisible ? new GridLength(5) : new GridLength(0);
        DocumentHost.ColumnDefinitions[2].Width = showPreview ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        TocToggle.IsEnabled = showPreview && TocList.ItemCount > 0;
        if (!showPreview)
        {
            SetTocVisible(false);
        }
    }

    private void ApplyPreferences()
    {
        if (Application.Current is not null)
        {
            Application.Current.RequestedThemeVariant = IsHighContrastEnabled()
                ? ThemeVariant.Default
                : _preferences.Theme switch
            {
                ReaderColorTheme.Light => ThemeVariant.Light,
                ReaderColorTheme.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
        }

        SelectTag(ViewModePicker, _viewMode.ToString());
        UpdateDocumentLayout();
    }

    private string ResolveReaderTheme()
    {
        if (IsHighContrastEnabled())
        {
            return ActualThemeVariant == ThemeVariant.Dark ? "dark" : "light";
        }

        return _preferences.Theme switch
        {
            ReaderColorTheme.Light => "light",
            ReaderColorTheme.Dark => "dark",
            ReaderColorTheme.Sepia => "sepia",
            _ => ActualThemeVariant == ThemeVariant.Dark ? "dark" : "light"
        };
    }

    private bool IsHighContrastEnabled() =>
        _platformSettings?.GetColorValues().ContrastPreference == ColorContrastPreference.High;

    private void OnPlatformColorValuesChanged(object? sender, PlatformColorValues e)
    {
        Dispatcher.UIThread.Post(ApplyPreferences);
    }

    private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width < 900)
        {
            SetTocVisible(false);
        }
        else if (TocToggle.IsChecked == true)
        {
            SetTocVisible(true);
        }
    }

    private void SetTocVisible(bool visible)
    {
        var canShow = !_isFocusMode
            && !PageWorkspace.IsVisible
            && Bounds.Width >= 900
            && _viewMode is ReaderViewMode.Preview or ReaderViewMode.SideBySide
            && TocList.ItemCount > 0;
        TocPane.IsVisible = visible && canShow;
        TocToggle.IsChecked = TocPane.IsVisible;
    }

    private void ShowWorkspace(string title, string subtitle, Control content)
    {
        SetFocusMode(false);
        // NativeWebView is not guaranteed to participate in normal sibling z-order on
        // every Linux backend. Remove the document surface while a page workspace is
        // open so WebKit cannot paint through Settings, About, or Recent files.
        DocumentHost.IsVisible = false;
        ReaderWebView.IsVisible = false;
        EmptyState.IsVisible = false;
        PageWorkspaceTitle.Text = title;
        PageWorkspaceSubtitle.Text = subtitle;
        PageWorkspaceContent.Content = content;
        PageWorkspace.IsVisible = true;
        SetTocVisible(false);
    }

    private void HideWorkspace()
    {
        if (_activeRecentFilesView is not null)
        {
            _activeRecentFilesView.OpenFileRequested -= OnEmptyStateOpenFileRequested;
            _activeRecentFilesView.ClearRecentFilesRequested -= OnClearRecentFilesRequested;
            _activeRecentFilesView.RecentFileInvoked -= OnRecentFileInvoked;
            _activeRecentFilesView = null;
        }

        if (_activeSettingsView is not null)
        {
            _activeSettingsView.PreferencesChanged -= OnWorkspacePreferencesChanged;
            _activeSettingsView.ClearRecentFilesRequested -= OnClearRecentFilesRequested;
            _activeSettingsView = null;
        }

        if (_activeAboutView is not null)
        {
            _activeAboutView.LinkRequested -= OnAboutLinkRequested;
            _activeAboutView = null;
        }

        PageWorkspaceContent.Content = null;
        PageWorkspace.IsVisible = false;
        DocumentHost.IsVisible = _currentFilePath is not null;
        EmptyState.IsVisible = _currentFilePath is null;
        UpdateDocumentLayout();
        SetTocVisible(TocList.ItemCount > 0 && Bounds.Width >= 900);
    }

    private void OnCloseWorkspaceClicked(object? sender, RoutedEventArgs e) => HideWorkspace();

    private void OnDismissMessageClicked(object? sender, RoutedEventArgs e) => HideMessage();

    private void OnEmptyStateOpenFileRequested(object? sender, EventArgs e) => OnOpenClicked(this, new RoutedEventArgs());

    private async void OnRecentFileInvoked(object? sender, string path) => await LoadDocumentAsync(path, addToRecent: true);

    private void OnClearRecentFilesRequested(object? sender, EventArgs e)
    {
        _preferences.RecentFiles.Clear();
        if (!_preferencesStore.Save(_preferences))
        {
            ShowMessage(SettingsNotSavedMessage);
        }
        RefreshRecentFiles();
    }

    private void RefreshRecentFiles()
    {
        _preferences.RecentFiles = _preferences.RecentFiles
            .Where(File.Exists)
            .Distinct(FilePathComparer)
            .Take(8)
            .ToList();
        var recentFiles = GetRecentFileViews();
        EmptyState.SetRecentFiles(recentFiles);
        _activeRecentFilesView?.SetRecentFiles(recentFiles);
        _activeSettingsView?.SetRecentFileCount(recentFiles.Count);
    }

    private IReadOnlyList<RecentFileView> GetRecentFileViews() =>
        _preferences.RecentFiles.Select(path => new RecentFileView(path)).ToList();

    private static string FormatDocumentStats(int wordCount, int estimatedReadMinutes, int headingCount)
    {
        var readTime = estimatedReadMinutes == 1 ? "1 min read" : $"{estimatedReadMinutes} min read";
        var headings = headingCount == 1 ? "1 heading" : $"{headingCount:N0} headings";
        return $"{wordCount:N0} words - {readTime} - {headings}";
    }

    private bool IsCurrentGeneratedDocument(Uri uri)
    {
        return _currentHtmlUri is not null
            && uri.IsFile
            && string.Equals(uri.LocalPath, _currentHtmlUri.LocalPath, StringComparison.Ordinal);
    }

    private static string? NormalizeScriptString(string? value)
    {
        if (string.IsNullOrEmpty(value) || value[0] != '"')
        {
            return value;
        }

        try
        {
            return JsonSerializer.Deserialize<string>(value);
        }
        catch (JsonException)
        {
            return value;
        }
    }

    private Uri CreateVersionedDocumentUri(Uri documentUri, string? fragment = null)
    {
        var builder = new UriBuilder(documentUri)
        {
            Query = $"render={++_renderVersion}",
            Fragment = fragment is null ? string.Empty : Uri.EscapeDataString(fragment)
        };
        return builder.Uri;
    }

    private void TryOpenWithDesktop(string target, string errorMessage)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowMessage(errorMessage);
        }
    }

    private static bool IsMarkdownFile(string? path)
    {
        var extension = Path.GetExtension(path);
        return string.Equals(extension, ".md", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".markdown", StringComparison.OrdinalIgnoreCase);
    }

    private static void SelectTag(ComboBox comboBox, string value)
    {
        comboBox.SelectedItem = comboBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag as string, value, StringComparison.OrdinalIgnoreCase));
    }

    private void ShowMessage(string message)
    {
        MessageText.Text = message;
        MessageBar.IsVisible = true;
    }

    private void HideMessage()
    {
        MessageText.Text = string.Empty;
        MessageBar.IsVisible = false;
    }

}
