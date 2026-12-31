using System.Net;
using Avalonia.Controls;
using Avalonia.Threading;
using Openza.Reader.Avalonia.Platform;
using Openza.Reader.Avalonia.Views;
using Openza.Reader.Feeds;
using Openza.Reader.Models;
using Openza.Reader.Services;

namespace Openza.Reader.Avalonia;

// Followed websites: the sidebar lines, the article list and the article itself.
public sealed partial class MainWindow
{
    // One for every window of this process, so two windows do not write over each other.
    private static FeedLibrary? _sharedLibrary;
    private static readonly FeedClient Client = new();
    // Gives the names of the feeds that could not be updated.
    private static Task<List<string>>? _refreshing;
    private static DateTimeOffset _lastRefresh;
    // Another Reader window is often another process; its changes arrive as changed files.
    private static FileSystemWatcher? _libraryWatcher;
    private static event Action? FeedsChanged;
    // Raised by the window that marked an article read, for the others.
    private static event Action<MainWindow>? ArticleRead;
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(30);

    private static FeedLibrary Library => _sharedLibrary ??= new FeedLibrary(Desktop.LibraryFolder);

    // Null while a file is shown; empty for all unread; otherwise a feed's id.
    private string? _feed;
    private ArticleRow? _article;
    // A newer choice made while an article or file is being opened wins.
    private int _openRequest;
    // Unread articles opened since the list was chosen stay in it, so it does not jump under the pointer.
    private readonly HashSet<string> _keptInUnread = [];
    // Pages asked for and, when they gave nothing, not asked again until the app is restarted.
    private readonly HashSet<string> _fetching = [], _unreadable = [];
    private readonly DispatcherTimer _refreshTimer = new() { Interval = RefreshEvery };

    private void SetUpFeeds()
    {
        Feeds.SelectionChanged += (_, _) =>
        {
            if (!_fillingLists && Feeds.SelectedItem is FeedRow row) ShowFeed(row.Id);
        };
        Articles.SelectionChanged += async (_, _) =>
        {
            if (!_fillingLists && Articles.SelectedItem is ArticleRow row) await OpenArticleAsync(row);
        };
        AddFeedButton.Click += async (_, _) => await AddFeedAsync();
        AddFeedSmall.Click += async (_, _) => await AddFeedAsync();
        Empty.AddFeedRequested += async (_, _) => await AddFeedAsync();
        ListSidebarButton.Click += (_, _) => ToggleSidebar();
        MarkReadButton.Click += (_, _) => MarkAllRead();
        RefreshButton.Click += async (_, _) => await RefreshFeedsAsync(sayProblems: true);
        var remove = new MenuItem { Header = "Remove feed" };
        remove.Click += (_, _) =>
        {
            if (remove.DataContext is FeedRow { IsFeed: true } row) RemoveFeed(row);
        };
        var menu = new ContextMenu { ItemsSource = new[] { remove } };
        menu.Opening += (_, e) =>
        {
            // The line that was right-clicked, not the chosen one.
            if (_pointedFeed is not { IsFeed: true } row) e.Cancel = true;
            else remove.DataContext = row;
        };
        Feeds.ContextMenu = menu;
        Feeds.AddHandler(PointerPressedEvent, (_, e) => _pointedFeed = (e.Source as Control)?.DataContext as FeedRow,
            global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Feeds.ContextRequested += (_, e) => _pointedFeed = (e.Source as Control)?.DataContext as FeedRow ?? _pointedFeed;

        // In a short window both lists give way, so every line stays reachable by scrolling.
        SideLists.SizeChanged += (_, e) =>
        {
            Feeds.MaxHeight = Math.Min(300, e.NewSize.Height * 0.4);
            Recent.MaxHeight = Math.Min(260, e.NewSize.Height * 0.3);
        };
        WatchLibrary();
        Activated += (_, _) => ReloadLibrary();
        FeedsChanged += OnFeedsChanged;
        ArticleRead += OnArticleRead;
        _refreshTimer.Tick += async (_, _) => await RefreshFeedsAsync(sayProblems: false);
        _refreshTimer.Start();
        Closed += (_, _) =>
        {
            FeedsChanged -= OnFeedsChanged;
            ArticleRead -= OnArticleRead;
            _refreshTimer.Stop();
        };
        Opened += async (_, _) =>
        {
            if (DateTimeOffset.Now - _lastRefresh >= RefreshEvery) await RefreshFeedsAsync(sayProblems: false);
        };
        RefreshFeeds();
    }

    private FeedRow? _pointedFeed;

    private static void WatchLibrary()
    {
        if (_libraryWatcher is not null) return;
        // A moment's wait, so a burst of writes is read once.
        var reload = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        reload.Tick += (_, _) =>
        {
            reload.Stop();
            ReloadLibrary();
        };
        void Later(object sender, FileSystemEventArgs e) => Dispatcher.UIThread.Post(() =>
        {
            reload.Stop();
            reload.Start();
        });
        try
        {
            var folder = Path.Combine(Desktop.LibraryFolder, "Feeds");
            Directory.CreateDirectory(folder);
            _libraryWatcher = new FileSystemWatcher(folder, "*.json");
            _libraryWatcher.Changed += Later;
            _libraryWatcher.Created += Later;
            _libraryWatcher.Renamed += (sender, e) => Later(sender, e);
            _libraryWatcher.EnableRaisingEvents = true;
        }
        // Without a watcher the window still catches up when it is brought to the front.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException) { }
    }

    private static void ReloadLibrary()
    {
        if (Library.Reload()) FeedsChanged?.Invoke();
    }

    private void OnFeedsChanged()
    {
        if (_feed is not null)
        {
            if (_article is { } shown && Library.Feeds.All(f => f.Id != shown.FeedId)) ClearArticle();
            if (Library.Feeds.Count == 0) _feed = null;
            else if (_feed.Length > 0 && Library.Feeds.All(f => f.Id != _feed)) _feed = "";
            ShowDocument();
        }

        RefreshFeeds();
        if (_feed is not null) FillArticles();
        ShowWriteFailure();
    }

    private void ShowWriteFailure()
    {
        if (Library.TakeWriteFailure()) ShowMessage("Your feeds could not be saved on this computer.");
    }

    private void OnArticleRead(MainWindow sender)
    {
        if (sender != this) OnFeedsChanged();
    }

    private void RefreshFeeds()
    {
        var rows = new List<FeedRow>();
        if (Library.Feeds.Count > 0)
        {
            rows.Add(new FeedRow("", "Unread", Library.Feeds.Sum(f => Library.Unread(f.Id))));
            rows.AddRange(Library.Feeds.Select((f, place) => new FeedRow(f.Id, f.Title, Library.Unread(f.Id), place)));
        }

        var filling = _fillingLists;
        _fillingLists = true;
        Feeds.ItemsSource = rows;
        Feeds.SelectedItem = rows.FirstOrDefault(r => r.Id == _feed);
        _fillingLists = filling;
        Feeds.IsVisible = AddFeedSmall.IsVisible = rows.Count > 0;
        AddFeedButton.IsVisible = rows.Count == 0;
    }

    private async Task AddFeedAsync()
    {
        var found = await new AddFeedWindow(Client).ShowDialog<FoundFeed?>(this);
        if (found is null) return;
        var feed = Library.Add(found);
        FeedsChanged?.Invoke();
        ShowFeed(feed.Id);
    }

    private void RemoveFeed(FeedRow row)
    {
        var shown = _feed == row.Id || _article?.FeedId == row.Id;
        Library.Remove(row.Id);
        if (shown && _feed is not null)
        {
            _feed = Library.Feeds.Count > 0 ? "" : null;
            ClearArticle();
        }
        FeedsChanged?.Invoke();
        ShowDocument();
    }

    private void ShowFeed(string id)
    {
        ClosePage();
        SetFocusMode(false);
        _feed = id;
        _keptInUnread.Clear();
        MessageBar.IsVisible = false;
        FindBar.IsVisible = false;
        ClearArticle();
        // A file left open is closed, so it does not come back on top of the list.
        _renderRequest++;
        _file = _shownFile = null;
        _watcher?.Dispose();
        _fillingLists = true;
        Contents.ItemsSource = null;
        Recent.SelectedItem = null;
        _fillingLists = false;
        Title = "Openza Reader";
        RefreshFeeds();
        FillArticles();
        if (Articles.ItemCount > 0) Articles.ScrollIntoView(0);
        ShowDocument();
    }

    // A file that could not be read leaves the reader where it was.
    private async Task ReturnToFeedsAsync(string feed, ArticleRow? article)
    {
        if (Library.Feeds.Count == 0) return;
        _feed = Library.Feeds.Any(f => f.Id == feed) ? feed : "";
        _article = article is not null && Library.Feeds.Any(f => f.Id == article.FeedId) ? article : null;
        _file = _shownFile = null;
        RefreshFeeds();
        FillArticles();
        ShowDocument();
        await RenderArticleAsync(keepScroll: false);
    }

    // Called when a file is opened instead.
    private void LeaveFeeds()
    {
        if (_feed is null) return;
        _feed = null;
        ClearArticle();
        ListPane.IsVisible = false;
        LeftCommands.IsVisible = true;
        RefreshFeeds();
    }

    private void ClearArticle()
    {
        _article = null;
        _openRequest++;
        _renderRequest++;
        _pageReady = false;
        _pageUri = null;
    }

    private void FillArticles()
    {
        if (_feed is not { } feedId) return;
        var all = feedId.Length == 0;
        var shown = Library.Feeds
            .Where(f => all || f.Id == feedId)
            .SelectMany(f => Library.Articles(f.Id).Select(a => (Feed: f, Article: a)))
            .Where(x => !all || !x.Article.Read || _keptInUnread.Contains(x.Feed.Id + x.Article.Id))
            .OrderByDescending(x => x.Article.Published);

        string? last = null;
        var rows = new List<ArticleRow>();
        foreach (var (feed, article) in shown)
        {
            var day = Day(article.Published);
            rows.Add(new ArticleRow(article, feed.Id, feed.Title, day == last ? null : day));
            last = day;
        }

        var selected = _article;
        _fillingLists = true;
        Articles.ItemsSource = rows;
        if (selected is not null)
        {
            var same = rows.FirstOrDefault(r => r.FeedId == selected.FeedId && r.Article.Id == selected.Article.Id);
            Articles.SelectedItem = same;
            if (same is not null) _article = same;
        }
        _fillingLists = false;

        ListTitle.Text = all ? "Unread" : Library.Feeds.FirstOrDefault(f => f.Id == feedId)?.Title;
        ListEmpty.Text = all ? "Nothing unread." : "No articles yet.";
        ListEmpty.IsVisible = rows.Count == 0;
    }

    private static string Day(DateTimeOffset published)
    {
        var date = published.ToLocalTime().Date;
        var today = DateTime.Today;
        return date == today ? "Today"
            : date == today.AddDays(-1) ? "Yesterday"
            : date.ToString(date.Year == today.Year ? "d MMMM" : "d MMMM yyyy");
    }

    private async Task OpenArticleAsync(ArticleRow row)
    {
        // The list can still be on screen for a moment while a file is being opened instead.
        if (_feed is null) return;
        ClosePage();
        var request = ++_openRequest;
        await CloseFindAsync();
        if (request != _openRequest || Library.Feeds.All(f => f.Id != row.FeedId)) return;
        _article = row;
        _keptInUnread.Add(row.FeedId + row.Article.Id);
        if (row.Unread)
        {
            Library.MarkRead(row.FeedId, [row.Article]);
            row.Refresh();
            RefreshFeeds();
            ShowWriteFailure();
            ArticleRead?.Invoke(this);
        }
        var fetch = FetchFullArticleAsync(row);
        await RenderArticleAsync(keepScroll: false);
        await fetch;
    }

    // Asked for only when an article is opened, so no site is visited for what nobody reads.
    private async Task FetchFullArticleAsync(ArticleRow row)
    {
        var article = row.Article;
        var key = row.FeedId + article.Id;
        if (!FullArticle.Wanted(row.Article) || _unreadable.Contains(key) || !_fetching.Add(key)) return;
        string? full = null;
        try { full = await Task.Run(() => Client.FetchArticleAsync(article)); }
        // A page Reader cannot make sense of leaves the feed's own text on screen.
        catch (Exception) { }
        _fetching.Remove(key);
        if (full is null) _unreadable.Add(key);
        // Text fetched for an article that has changed meanwhile is dropped.
        else if (!Library.SetFullText(row.FeedId, article, full)) full = null;
        if (_article is { } shown && shown.FeedId + shown.Article.Id == key)
        {
            // The row may still hold the article as it was before a refresh.
            if (full is not null) shown.Article.FullHtml = full;
            await RenderArticleAsync(keepScroll: true);
        }
    }

    private async Task RenderArticleAsync(bool keepScroll)
    {
        if (_article is not { } row) return;
        var request = ++_renderRequest;
        var article = row.Article;
        try
        {
            var scroll = keepScroll ? await ReadScrollAsync() : null;
            var content = article.FullHtml ?? article.Html;
            var words = DocumentStatsCalculator.CountWords(WebUtility.HtmlDecode(
                System.Text.RegularExpressions.Regex.Replace(content, "<[^>]+>", " ")));
            var note = $"{row.Source} · {Day(article.Published)} {row.Time}";
            if (words > 100) note += $" · {DocumentStatsCalculator.EstimateReadMinutes(words)} min read";
            var loading = _fetching.Contains(row.FeedId + article.Id);
            if (loading) note += " · Loading the full article…";
            // A summary or headline that could not be filled out points to the website.
            if (!loading && article.Link.Length > 0 && article.FullHtml is null && FullArticle.Wanted(article))
                content += $"<p><a href=\"{WebUtility.HtmlEncode(article.Link)}\">Read it on the website</a></p>";
            var body = $"<h1>{WebUtility.HtmlEncode(article.Title)}</h1>\n{content}";
            var html = _shell.Build(new MarkdownRenderResult(body, [], article.Title, new DocumentStats(words, 0, 0)),
                article.Title, PageTheme(), _preferences.AllowRemoteImages, PageScript, PageStyle, note, localImages: false);
            var uri = await _pages.WriteAsync("article:" + row.FeedId + article.Id, html);
            if (request != _renderRequest) return;

            Title = $"{article.Title} - Openza Reader";
            _restoreScroll = scroll;
            _pageReady = false;
            _pageUri = new UriBuilder(uri) { Query = "v=" + ++_pageVersion }.Uri;
            ShowDocument();
            Web.Navigate(_pageUri);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ShowMessage("The article could not be opened.");
        }
    }

    private void OpenOriginal()
    {
        if (_article?.Article.Link is { Length: > 0 } link) OpenOutside(new Uri(link));
    }

    private void MarkAllRead()
    {
        if (_feed is null || Articles.ItemsSource is not IEnumerable<ArticleRow> rows) return;
        foreach (var feed in rows.GroupBy(r => r.FeedId))
            Library.MarkRead(feed.Key, feed.Select(r => r.Article));
        ShowWriteFailure();
        _keptInUnread.Clear();
        FeedsChanged?.Invoke();
    }

    private async Task RefreshFeedsAsync(bool sayProblems)
    {
        if (Library.Feeds.Count == 0) return;
        RefreshButton.IsEnabled = false;
        // A visit already under way, from this window or another, is enough.
        var running = _refreshing;
        if (running is null || running.IsCompleted)
            running = _refreshing = VisitFeedsAsync();
        var failed = await running;
        RefreshButton.IsEnabled = true;
        if (sayProblems && failed.Count > 0 && _feed is not null)
            ShowMessage(failed.Count == 1 ? $"{failed[0]} could not be updated." : $"{failed.Count} feeds could not be updated.");
    }

    private static async Task<List<string>> VisitFeedsAsync()
    {
        var failed = new List<string>();
        _lastRefresh = DateTimeOffset.Now;
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(Library.Feeds.ToList().Select(async feed =>
        {
            await gate.WaitAsync();
            try
            {
                var result = await Task.Run(() => Client.FetchAsync(feed));
                // Back on the screen's thread, where the library is used.
                Library.Update(feed.Id, result);
            }
            // One bad feed must not stop the others, or the app.
            catch (Exception) { failed.Add(feed.Title); }
            finally { gate.Release(); }
        }));
        FeedsChanged?.Invoke();
        return failed;
    }
}
