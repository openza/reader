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
    private readonly List<Feed> _feeds;
    private readonly Dictionary<string, List<Article>> _articles = [];

    public FeedLibrary(string folder)
    {
        _folder = Path.Combine(folder, "Feeds");
        _feeds = Read<List<Feed>>(ListPath) ?? [];
        foreach (var feed in _feeds) _articles[feed.Id] = Read<List<Article>>(ArticlesPath(feed.Id)) ?? [];
    }

    /// <summary>Set when the last write failed, so the app can say so.</summary>
    public bool WriteFailed { get; private set; }

    public IReadOnlyList<Feed> Feeds => _feeds;

    public IReadOnlyList<Article> Articles(string feedId) =>
        _articles.TryGetValue(feedId, out var list) ? list : [];

    public int Unread(string feedId) => Articles(feedId).Count(a => !a.Read);

    public Feed Add(FoundFeed found)
    {
        var url = found.Address.AbsoluteUri;
        if (_feeds.FirstOrDefault(f => f.Url == url) is { } known) return known;
        var feed = new Feed
        {
            Id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..24].ToLowerInvariant(),
            Url = url,
            Title = found.Feed.Title,
            ETag = found.ETag,
            LastModified = found.LastModified
        };
        _feeds.Add(feed);
        _articles[feed.Id] = Newest(found.Feed.Articles);
        SaveArticles(feed.Id);
        SaveList();
        return feed;
    }

    public void Remove(string feedId)
    {
        if (_feeds.RemoveAll(f => f.Id == feedId) == 0) return;
        _articles.Remove(feedId);
        SaveList();
        Try(() => File.Delete(ArticlesPath(feedId)));
    }

    /// <summary>Takes in what a visit found. What has been read stays read.</summary>
    public void Update(string feedId, FetchResult result)
    {
        if (result.Feed is null || _feeds.FirstOrDefault(f => f.Id == feedId) is not { } feed) return;
        var merged = Articles(feedId).ToDictionary(a => a.Id);
        foreach (var article in result.Feed.Articles)
        {
            if (merged.TryGetValue(article.Id, out var old))
            {
                article.Read = old.Read;
                // Kept while the feed says the same; a changed article is fetched again.
                if (old.Html == article.Html) article.FullHtml = old.FullHtml;
                // A feed without dates would otherwise move everything to the top on each visit.
                if (old.Published < article.Published) article.Published = old.Published;
            }
            merged[article.Id] = article;
        }

        _articles[feedId] = Newest(merged.Values);
        (feed.Title, feed.ETag, feed.LastModified) = (result.Feed.Title, result.ETag, result.LastModified);
        SaveArticles(feedId);
        SaveList();
    }

    public void SetFullText(string feedId, string articleId, string html)
    {
        if (Articles(feedId).FirstOrDefault(a => a.Id == articleId) is not { } article) return;
        article.FullHtml = html;
        SaveArticles(feedId);
    }

    public void MarkRead(string feedId, IEnumerable<Article> articles)
    {
        var changed = false;
        foreach (var article in articles.Where(a => !a.Read))
        {
            article.Read = true;
            changed = true;
        }
        if (changed) SaveArticles(feedId);
    }

    private static List<Article> Newest(IEnumerable<Article> articles) =>
        articles.OrderByDescending(a => a.Published).Take(FeedParser.ArticleLimit).ToList();

    private string ListPath => Path.Combine(_folder, "feeds.json");

    private string ArticlesPath(string feedId) => Path.Combine(_folder, feedId + ".json");

    private void SaveList() => Write(ListPath, _feeds);

    private void SaveArticles(string feedId) => Write(ArticlesPath(feedId), _articles[feedId]);

    private static T? Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null; }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            // Keep the unreadable file aside instead of writing over it.
            try { File.Copy(path, path + ".damaged", overwrite: true); }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            return null;
        }
    }

    private void Write<T>(string path, T value) => Try(() =>
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value));
        File.Move(path + ".tmp", path, overwrite: true);
    });

    private void Try(Action write)
    {
        try
        {
            write();
            WriteFailed = false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            WriteFailed = true;
        }
    }
}
