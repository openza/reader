using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Openza.Reader.Feeds;

/// <summary>
/// The followed feeds and their articles, kept on this computer: a list of feeds and one file of articles each.
/// </summary>
public sealed class FeedLibrary
{
    private readonly string _folder;
    private readonly List<Feed> _feeds = [];
    private readonly Dictionary<string, List<Article>> _articles = [];
    // Each file as this process last read or wrote it, to tell when another has changed it.
    private readonly Dictionary<string, string> _seen = [];
    // Read marks not yet stored, so that reading the disk again does not lose them.
    private readonly Dictionary<string, HashSet<string>> _unsavedRead = [];
    private bool _locked, _writeFailed, _readFailed, _unannounced;

    public FeedLibrary(string folder)
    {
        _folder = Path.Combine(folder, "Feeds");
        _feeds.AddRange(Read<List<Feed>>(ListPath) ?? []);
        foreach (var feed in _feeds) _articles[feed.Id] = Read<List<Article>>(ArticlesPath(feed.Id)) ?? [];
        _unannounced = false;
    }

    /// <summary>True once after a write has failed, so the app can say so.</summary>
    public bool TakeWriteFailure()
    {
        var failed = _writeFailed;
        _writeFailed = false;
        return failed;
    }

    public IReadOnlyList<Feed> Feeds => _feeds;

    /// <summary>Takes in what another Reader process has written. False when there is nothing new.</summary>
    public bool Reload()
    {
        if (Changed(ListPath) || _feeds.Any(f => Changed(ArticlesPath(f.Id))))
        {
            using var held = Lock(reloadAll: true);
            if (held is null) return false;
        }

        // A change may already have been read by an earlier write of this process, without the screen hearing of it.
        var news = _unannounced;
        _unannounced = false;
        return news;
    }

    private bool Changed(string path)
    {
        try { return File.Exists(path) && File.ReadAllText(path) != _seen.GetValueOrDefault(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return false; }
    }

    public IReadOnlyList<Article> Articles(string feedId) =>
        _articles.TryGetValue(feedId, out var list) ? list : [];

    public int Unread(string feedId) => Articles(feedId).Count(a => !a.Read);

    public Feed Add(FoundFeed found)
    {
        var url = found.Address.AbsoluteUri;
        using var held = Lock();
        if (_feeds.FirstOrDefault(f => f.Url == url) is { } known) return known;
        var feed = new Feed
        {
            Id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..24].ToLowerInvariant(),
            Url = url,
            Title = found.Feed.Title
        };
        _feeds.Add(feed);
        _articles[feed.Id] = Newest(found.Feed.Articles);
        // Remembered as seen only once the articles are stored, so a failed write is fetched again.
        if (SaveArticles(feed.Id)) (feed.ETag, feed.LastModified) = (found.ETag, found.LastModified);
        SaveList();
        return feed;
    }

    public void Remove(string feedId)
    {
        using var held = Lock();
        if (_feeds.RemoveAll(f => f.Id == feedId) == 0) return;
        _articles.Remove(feedId);
        if (SaveList()) Try(() => File.Delete(ArticlesPath(feedId)));
    }

    /// <summary>Takes in what a visit found. What has been read stays read.</summary>
    public void Update(string feedId, FetchResult result)
    {
        if (result.Feed is null) return;
        using var held = Lock(feedId);
        if (_feeds.FirstOrDefault(f => f.Id == feedId) is not { } feed) return;
        var merged = Articles(feedId).ToDictionary(a => a.Id);
        foreach (var article in result.Feed.Articles)
        {
            if (merged.TryGetValue(article.Id, out var old))
            {
                article.Read = old.Read;
                // Kept while the feed says the same; a changed article is fetched again.
                if (Same(old, article)) article.FullHtml = old.FullHtml;
                // A feed without dates would otherwise move everything to the top on each visit.
                if (old.Published < article.Published) article.Published = old.Published;
            }
            merged[article.Id] = article;
        }

        _articles[feedId] = Newest(merged.Values);
        feed.Title = result.Feed.Title;
        if (SaveArticles(feedId)) (feed.ETag, feed.LastModified) = (result.ETag, result.LastModified);
        SaveList();
    }

    /// <summary>False when the article has changed or gone since its page was asked for.</summary>
    public bool SetFullText(string feedId, Article asked, string html)
    {
        using var held = Lock(feedId);
        if (Articles(feedId).FirstOrDefault(a => a.Id == asked.Id) is not { } article || !Same(article, asked)) return false;
        article.FullHtml = html;
        SaveArticles(feedId);
        return true;
    }

    public void MarkRead(string feedId, IEnumerable<Article> articles)
    {
        var passed = articles.Where(a => !a.Read).ToList();
        if (passed.Count == 0) return;
        if (!_unsavedRead.TryGetValue(feedId, out var unsaved)) _unsavedRead[feedId] = unsaved = [];
        unsaved.UnionWith(passed.Select(a => a.Id));
        using var held = Lock(feedId);
        // A refresh may have replaced the objects the screen still holds.
        var ids = passed.Select(a => a.Id).ToHashSet();
        foreach (var article in passed.Concat(Articles(feedId).Where(a => ids.Contains(a.Id)))) article.Read = true;
        if (_articles.ContainsKey(feedId)) SaveArticles(feedId);
    }

    private static bool Same(Article one, Article other) => one.Html == other.Html && one.Link == other.Link;

    /// <summary>
    /// Another Reader process may be running, so every change is made to what is on disk now, one process at a time.
    /// </summary>
    private IDisposable? Lock(string? feedId = null, bool reloadAll = false)
    {
        FileStream? held = null;
        for (var attempt = 0; attempt < 100 && held is null; attempt++)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                held = new FileStream(Path.Combine(_folder, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) { Thread.Sleep(20); }
            catch (UnauthorizedAccessException) { break; }
        }

        // Without the lock the change stays on screen but is not written over another process's work.
        if (held is null)
        {
            _writeFailed = true;
            return null;
        }

        _readFailed = false;
        if (Read<List<Feed>>(ListPath) is { } feeds)
        {
            _feeds.Clear();
            _feeds.AddRange(feeds);
            foreach (var gone in _articles.Keys.Except(feeds.Select(f => f.Id)).ToList()) _articles.Remove(gone);
            foreach (var feed in feeds.Where(f => reloadAll || f.Id == feedId || !_articles.ContainsKey(f.Id)))
                if (Read<List<Article>>(ArticlesPath(feed.Id)) is { } articles)
                {
                    if (_unsavedRead.TryGetValue(feed.Id, out var unsaved))
                        foreach (var article in articles.Where(a => unsaved.Contains(a.Id))) article.Read = true;
                    _articles[feed.Id] = articles;
                }
        }

        // What could not be read must not be written over.
        if (_readFailed)
        {
            held.Dispose();
            _writeFailed = true;
            return null;
        }

        _locked = true;
        return new Held(this, held);
    }

    private sealed class Held(FeedLibrary library, FileStream file) : IDisposable
    {
        public void Dispose()
        {
            library._locked = false;
            file.Dispose();
        }
    }

    private static List<Article> Newest(IEnumerable<Article> articles) =>
        articles.OrderByDescending(a => a.Published).Take(FeedParser.ArticleLimit).ToList();

    private string ListPath => Path.Combine(_folder, "feeds.json");

    private string ArticlesPath(string feedId) => Path.Combine(_folder, feedId + ".json");

    private bool SaveList() => Write(ListPath, _feeds);

    private bool SaveArticles(string feedId)
    {
        if (!Write(ArticlesPath(feedId), _articles[feedId])) return false;
        _unsavedRead.Remove(feedId);
        return true;
    }

    private T? Read<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path);
            if (_seen.GetValueOrDefault(path) != text) _unannounced = true;
            _seen[path] = text;
            return JsonSerializer.Deserialize<T>(text);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            if (exception is not JsonException) _readFailed = true;
            // Keep the unreadable file aside instead of writing over it.
            try { File.Copy(path, path + ".damaged", overwrite: true); }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            return null;
        }
    }

    private bool Write<T>(string path, T value) => _locked && Try(() =>
    {
        var text = JsonSerializer.Serialize(value);
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, overwrite: true);
        _seen[path] = text;
    });

    private bool Try(Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _writeFailed = true;
            return false;
        }
    }
}
