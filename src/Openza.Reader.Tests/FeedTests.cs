using Xunit;
using System.Net;
using System.Text;
using Openza.Reader.Feeds;
using Openza.Reader.Models;
using Openza.Reader.Services;

namespace Openza.Reader.Tests;

public sealed class FeedTests : IDisposable
{
    private static readonly Uri Address = new("https://example.com/feed.xml");
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly string _folder = Directory.CreateTempSubdirectory("reader-feeds").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static ParsedFeed Parse(string xml) => FeedParser.Parse(Encoding.UTF8.GetBytes(xml), Address, Now)!;

    private static string Rss(params string[] items) =>
        $"<rss version=\"2.0\" xmlns:content=\"http://purl.org/rss/1.0/modules/content/\" xmlns:media=\"http://search.yahoo.com/mrss/\"><channel><title>Field &amp;amp; Notes</title>{string.Concat(items)}</channel></rss>";

    private static string Item(string id, string body = "Text", string date = "Sun, 31 May 2026 09:10:00 GMT") =>
        $"<item><title>Title {id}</title><link>/posts/{id}</link><guid isPermaLink=\"false\">{id}</guid><pubDate>{date}</pubDate><description><![CDATA[{body}]]></description></item>";

    [Fact]
    public void ReadsRss()
    {
        var feed = Parse(Rss("<item><title>One</title><link>/one</link><pubDate>Sun, 31 May 2026 09:10:00 EST</pubDate>"
            + "<media:content url=\"https://example.com/a.jpg\"/><description>Short</description>"
            + "<content:encoded><![CDATA[<p>Full</p><p>text</p>]]></content:encoded></item>"));

        Assert.Equal("Field & Notes", feed.Title);
        var article = Assert.Single(feed.Articles);
        Assert.Equal("https://example.com/one", article.Link);
        Assert.Equal("Full text", article.Summary);
        Assert.Equal(new DateTimeOffset(2026, 5, 31, 14, 10, 0, TimeSpan.Zero), article.Published);
    }

    [Fact]
    public void ReadsAtom()
    {
        var feed = Parse("""
            <feed xmlns="http://www.w3.org/2005/Atom"><title>Atom</title>
              <entry><title>One</title><id>urn:1</id><link rel="self" href="/self"/><link href="/one"/>
                <updated>2026-05-30T10:00:00Z</updated>
                <content type="xhtml"><div xmlns="http://www.w3.org/1999/xhtml"><p>Hello</p></div></content></entry>
            </feed>
            """);

        var article = Assert.Single(feed.Articles);
        Assert.Equal("urn:1", article.Id);
        Assert.Equal("https://example.com/one", article.Link);
        Assert.Contains("<p>Hello</p>", article.Html);
    }

    [Fact]
    public void ReadsRdf()
    {
        var feed = Parse("""
            <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#" xmlns="http://purl.org/rss/1.0/">
              <channel><title>Old</title></channel><item><title>One</title><link>https://example.com/one</link></item>
            </rdf:RDF>
            """);

        Assert.Equal("Old", feed.Title);
        Assert.Equal(Now, Assert.Single(feed.Articles).Published);
    }

    [Fact]
    public void RemovesAnythingThatCouldRunOrReachLocalFiles()
    {
        var body = "<script>x()</script><img src=\"file:///etc/passwd\" onerror=\"x()\"><img src=\"/a.png\">"
            + "<a href=\"javascript:x()\">a</a><a href=\"file:///c:/x.md\">b</a><iframe src=\"https://example.com\"></iframe>"
            + "<form><input></form><p style=\"position:fixed\" id=\"q\">ok</p>";

        var html = Parse(Rss(Item("1", body))).Articles[0].Html;

        foreach (var bad in new[] { "script", "file:", "onerror", "iframe", "<form", "<input", "style=", "id=" })
            Assert.DoesNotContain(bad, html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("https://example.com/a.png", html);
        Assert.Contains("<p>ok</p>", html);
    }

    [Fact]
    public void AWebPageIsNotAFeed() =>
        Assert.Null(FeedParser.Parse("<!doctype html><html><body>Hi</body></html>"u8.ToArray(), Address, Now));

    [Fact]
    public void AnArticlePageCannotShowLocalPictures()
    {
        var html = new HtmlShellBuilder().Build(new MarkdownRenderResult("<p/>", [], null, new DocumentStats(0, 0, 0)),
            "a", "light", allowRemoteImages: true, localImages: false);

        Assert.Contains("img-src http: https: data:;", html);
    }

    [Theory]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("feed://example.com/rss", "https://example.com/rss")]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("hello", null)]
    [InlineData("two words.com", null)]
    public void TakesOnlyWebAddresses(string typed, string? expected) =>
        Assert.Equal(expected, FeedClient.Normalize(typed)?.AbsoluteUri);

    [Fact]
    public async Task FindsTheFeedAWebsiteAnnounces()
    {
        var client = new FeedClient(new Site(uri => uri.AbsolutePath switch
        {
            "/" => "<html><head><link rel=\"alternate\" type=\"application/rss+xml\" href=\"/news.xml\"></head></html>",
            "/news.xml" => Rss(Item("1")),
            _ => null
        }));

        var found = await client.FindAsync("example.com");

        Assert.Equal("https://example.com/news.xml", found.Address.AbsoluteUri);
        Assert.Single(found.Feed.Articles);
    }

    [Fact]
    public async Task SaysWhenThereIsNoFeed()
    {
        var client = new FeedClient(new Site(uri => uri.AbsolutePath == "/" ? "<html></html>" : null));

        var error = await Assert.ThrowsAsync<FeedException>(() => client.FindAsync("example.com"));

        Assert.Equal("No feed was found at this address.", error.Message);
    }

    [Fact]
    public void KeepsWhatWasReadThroughAnUpdateAndARestart()
    {
        var library = new FeedLibrary(_folder);
        var feed = library.Add(new FoundFeed(Address, Parse(Rss(Item("1"))), null, null));
        library.MarkRead(feed.Id, library.Articles(feed.Id));

        library.Update(feed.Id, new FetchResult(Parse(Rss(Item("1", "Changed"), Item("2"))), "tag", null));

        var again = new FeedLibrary(_folder);
        Assert.Equal(1, again.Unread(feed.Id));
        Assert.Equal("Changed", again.Articles(feed.Id).Single(a => a.Id == "1").Summary);
        Assert.Equal("tag", again.Feeds[0].ETag);

        again.Remove(feed.Id);
        Assert.Empty(new FeedLibrary(_folder).Feeds);
    }

    private static string Page(string body) =>
        $"<!doctype html><html><head><title>Title 1</title></head><body><nav><a href=\"/\">Home</a></nav><article><h1>Title 1</h1>{body}</article></body></html>";

    private static string Paragraphs => string.Concat(Enumerable.Repeat(
        "<p>This is a long paragraph of the article, with enough words, commas, and sentences to be read as text.</p>", 12));

    [Fact]
    public void FillsOutASummaryFromTheArticlesPageAndCleansIt()
    {
        var article = Parse(Rss(Item("1", "Summary"))).Articles[0];
        var page = Page(Paragraphs + "<script>x()</script><img src=\"file:///etc/passwd\" onerror=\"x()\">");
        Assert.True(FullArticle.Wanted(article));

        var html = FullArticle.Extract(new MemoryStream(Encoding.UTF8.GetBytes(page)), new Uri(article.Link), article);

        Assert.Contains("long paragraph", html);
        foreach (var bad in new[] { "<script", "file:", "onerror", "<h1" })
            Assert.DoesNotContain(bad, html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void KeepsTheFeedsTextWhenThePageHasNoArticle()
    {
        var article = Parse(Rss(Item("1", "Summary"))).Articles[0];

        Assert.Null(FullArticle.Extract(new MemoryStream("<html><body><p>Sign in</p></body></html>"u8.ToArray()),
            new Uri(article.Link), article));
    }

    [Fact]
    public void KeepsAFetchedArticleUntilTheFeedChangesIt()
    {
        var library = new FeedLibrary(_folder);
        var feed = library.Add(new FoundFeed(Address, Parse(Rss(Item("1"))), null, null));
        Assert.True(library.SetFullText(feed.Id, library.Articles(feed.Id)[0], "<p>Whole</p>"));

        library.Update(feed.Id, new FetchResult(Parse(Rss(Item("1"))), null, null));
        Assert.Equal("<p>Whole</p>", new FeedLibrary(_folder).Articles(feed.Id)[0].FullHtml);

        library.Update(feed.Id, new FetchResult(Parse(Rss(Item("1", "Changed"))), null, null));
        Assert.Null(library.Articles(feed.Id)[0].FullHtml);
    }

    [Fact]
    public void TwoProcessesDoNotWriteOverEachOther()
    {
        var first = new FeedLibrary(_folder);
        var one = first.Add(new FoundFeed(Address, Parse(Rss(Item("1"), Item("2"))), null, null));
        var second = new FeedLibrary(_folder);
        var two = second.Add(new FoundFeed(new Uri("https://other.example/feed"), Parse(Rss(Item("3"))), null, null));

        first.MarkRead(one.Id, [first.Articles(one.Id)[0]]);
        second.MarkRead(one.Id, [second.Articles(one.Id)[1]]);

        var again = new FeedLibrary(_folder);
        Assert.Equal(2, again.Feeds.Count);
        Assert.Equal(0, again.Unread(one.Id));

        second.Remove(two.Id);
        first.Update(two.Id, new FetchResult(Parse(Rss(Item("4"))), null, null));
        Assert.Single(new FeedLibrary(_folder).Feeds);
    }

    [Fact]
    public void KeepsAnArticleReadWhenARefreshHasReplacedIt()
    {
        var library = new FeedLibrary(_folder);
        var feed = library.Add(new FoundFeed(Address, Parse(Rss(Item("1"))), null, null));
        var old = library.Articles(feed.Id)[0];

        library.Update(feed.Id, new FetchResult(Parse(Rss(Item("1"))), null, null));
        library.MarkRead(feed.Id, [old]);

        Assert.Equal(0, new FeedLibrary(_folder).Unread(feed.Id));
    }

    [Fact]
    public void DropsFetchedTextWhenTheArticleChangedMeanwhile()
    {
        var library = new FeedLibrary(_folder);
        var feed = library.Add(new FoundFeed(Address, Parse(Rss(Item("1"))), null, null));
        var asked = library.Articles(feed.Id)[0];

        library.Update(feed.Id, new FetchResult(Parse(Rss(Item("1", "Changed"))), null, null));

        Assert.False(library.SetFullText(feed.Id, asked, "<p>Old</p>"));
        Assert.Null(library.Articles(feed.Id)[0].FullHtml);
    }

    [Fact]
    public void FillsOutEvenALongSummary()
    {
        var atom = $"<feed xmlns=\"http://www.w3.org/2005/Atom\"><title>A</title><entry><id>1</id><title>T</title><link href=\"/1\"/><summary>{new string('a', 2000)}</summary></entry></feed>";

        Assert.True(FullArticle.Wanted(Parse(atom).Articles[0]));
    }

    [Fact]
    public void SeesWhatAnotherProcessHasRead()
    {
        var first = new FeedLibrary(_folder);
        var feed = first.Add(new FoundFeed(Address, Parse(Rss(Item("1"), Item("2"))), null, null));
        var second = new FeedLibrary(_folder);
        Assert.False(second.Reload());

        first.MarkRead(feed.Id, [first.Articles(feed.Id)[0]]);

        Assert.True(second.Reload());
        Assert.Equal(1, second.Unread(feed.Id));
        Assert.False(second.Reload());
        Assert.False(first.Reload());
    }

    [Theory]
    [InlineData("<link rel=\"alternate\" type=\"application/rss+xml\" href=\"/feed/\">")]
    [InlineData("<link rel=\"alternate\" type=\"application/rss+xml\" href=\"/feed/\"><link rel=\"alternate\" type=\"application/rss+xml\" href=\"/dotnet/feed/\">")]
    [InlineData("")]
    public async Task PrefersASectionsOwnFeedToTheSites(string links)
    {
        var client = new FeedClient(new Site(uri => uri.AbsolutePath.TrimEnd('/') switch
        {
            "/dotnet" => $"<html><head>{links}</head></html>",
            "/dotnet/feed" => Rss(Item("1")),
            "/feed" => Rss(Item("2")),
            _ => null
        }));

        var found = await client.FindAsync("devblogs.example/dotnet");

        Assert.Equal("/dotnet/feed", found.Address.AbsolutePath.TrimEnd('/'));
    }

    [Fact]
    public void KeepsAReadMarkThatCouldNotBeStored()
    {
        var library = new FeedLibrary(_folder);
        var feed = library.Add(new FoundFeed(Address, Parse(Rss(Item("1"), Item("2"))), null, null));
        // A folder where the new file should go makes the write fail.
        var blocked = Path.Combine(_folder, "Feeds", feed.Id + ".json.tmp");
        Directory.CreateDirectory(blocked);
        library.MarkRead(feed.Id, [library.Articles(feed.Id)[0]]);
        Assert.True(library.TakeWriteFailure());

        Directory.Delete(blocked);
        library.MarkRead(feed.Id, [library.Articles(feed.Id)[1]]);

        Assert.Equal(0, new FeedLibrary(_folder).Unread(feed.Id));
    }

    [Fact]
    public void StillReportsAnotherProcesssChangeAfterWritingItself()
    {
        var first = new FeedLibrary(_folder);
        var feed = first.Add(new FoundFeed(Address, Parse(Rss(Item("1"), Item("2"))), null, null));
        var second = new FeedLibrary(_folder);

        first.MarkRead(feed.Id, [first.Articles(feed.Id)[0]]);
        second.MarkRead(feed.Id, [second.Articles(feed.Id)[1]]);

        Assert.True(second.Reload());
        Assert.False(second.Reload());
    }

    private sealed class Site(Func<Uri, string?> page) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = page(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(body is null ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            {
                Content = new StringContent(body ?? ""),
                RequestMessage = request
            });
        }
    }
}
