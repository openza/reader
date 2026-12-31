using System.Net;
using AngleSharp.Html.Parser;

namespace Openza.Reader.Feeds;

/// <summary>A feed found at an address.</summary>
public sealed record FoundFeed(Uri Address, ParsedFeed Feed, string? ETag, string? LastModified);

/// <summary>Null Feed means nothing has changed since the last visit.</summary>
public sealed record FetchResult(ParsedFeed? Feed, string? ETag, string? LastModified);

public sealed class FeedException(string message) : Exception(message);

public sealed class FeedClient
{
    // Where sites commonly keep a feed they do not announce.
    private static readonly string[] CommonPaths = ["/feed", "/feed.xml", "/rss.xml", "/atom.xml", "/index.xml"];
    private readonly HttpClient _http;

    public FeedClient(HttpMessageHandler? handler = null)
    {
        // No cookies: a site learns nothing from one visit about the next.
        _http = new HttpClient(handler ?? new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(20),
            MaxResponseContentBufferSize = 8 * 1024 * 1024
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("OpenzaReader/1.0");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/atom+xml, application/rss+xml, application/xml;q=0.9, text/html;q=0.8, */*;q=0.5");
    }

    /// <summary>Takes a website or feed address, as typed, and finds its feed.</summary>
    public async Task<FoundFeed> FindAsync(string address, CancellationToken cancel = default)
    {
        var uri = Normalize(address) ?? throw new FeedException("That is not a web address.");
        var page = await GetAsync(uri, null, null, cancel)
            ?? throw new FeedException("The website could not be reached.");
        if (FeedParser.Parse(page.Bytes, page.Address, DateTimeOffset.Now) is { } direct)
            return new FoundFeed(page.Address, direct, page.ETag, page.LastModified);

        foreach (var candidate in Candidates(Announced(page.Bytes, page.Address).ToList(), page.Address))
        {
            Response? response;
            try { response = await GetAsync(candidate, null, null, cancel); }
            catch (FeedException) { continue; }
            if (response is null) continue;
            // A page's feed of its own comments is not what anyone means to follow.
            if (FeedParser.Parse(response.Bytes, response.Address, DateTimeOffset.Now) is { } feed
                && !feed.Title.StartsWith("Comments on", StringComparison.OrdinalIgnoreCase))
                return new FoundFeed(response.Address, feed, response.ETag, response.LastModified);
        }

        throw new FeedException("No feed was found at this address.");
    }

    // A section such as example.com/blog comes before the site around it, which often announces only its own feed.
    private static IEnumerable<Uri> Candidates(List<Uri> announced, Uri page)
    {
        var path = page.AbsolutePath.Trim('/');
        var own = new List<Uri>();
        if (path.Length > 0)
        {
            var folder = new Uri(page.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
            own.AddRange(announced.Where(a => a.Host == folder.Host
                && a.AbsolutePath.StartsWith(folder.AbsolutePath, StringComparison.OrdinalIgnoreCase)));
            // Only one level down: deeper addresses are usually single articles.
            if (!path.Contains('/') && !path.Contains('.'))
                own.AddRange(CommonPaths.Select(p => new Uri(folder, p.TrimStart('/'))));
        }

        return own.Concat(announced).Concat(CommonPaths.Select(p => new Uri(page, p))).Distinct().Take(16);
    }

    public async Task<FetchResult> FetchAsync(Feed feed, CancellationToken cancel = default)
    {
        var response = await GetAsync(new Uri(feed.Url), feed.ETag, feed.LastModified, cancel)
            ?? throw new FeedException("The website could not be reached.");
        if (response.Unchanged) return new FetchResult(null, feed.ETag, feed.LastModified);
        var parsed = FeedParser.Parse(response.Bytes, response.Address, DateTimeOffset.Now)
            ?? throw new FeedException("The address no longer gives a feed.");
        return new FetchResult(parsed, response.ETag, response.LastModified);
    }

    /// <summary>Reads an article from its web page. Null when the page cannot be read that way.</summary>
    public async Task<string?> FetchArticleAsync(Article article, CancellationToken cancel = default)
    {
        if (!Uri.TryCreate(article.Link, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        try
        {
            using var response = await _http.GetAsync(uri, cancel);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType is not ("text/html" or "application/xhtml+xml"))
                return null;
            using var page = await response.Content.ReadAsStreamAsync(cancel);
            return FullArticle.Extract(page, response.RequestMessage?.RequestUri ?? uri, article);
        }
        catch (HttpRequestException) { return null; }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return null; }
    }

    /// <summary>Adds https:// when the scheme is left out. Null for anything but a web address.</summary>
    public static Uri? Normalize(string address)
    {
        var text = address.Trim();
        if (text.StartsWith("feed://", StringComparison.OrdinalIgnoreCase)) text = "https://" + text[7..];
        if (text.Length == 0 || text.Any(char.IsWhiteSpace)) return null;
        if (!text.Contains("://")) text = "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            && (uri.Host.Contains('.') || uri.IsLoopback) ? uri : null;
    }

    private static IEnumerable<Uri> Announced(byte[] bytes, Uri address)
    {
        using var stream = new MemoryStream(bytes);
        var page = new HtmlParser().ParseDocument(stream);
        foreach (var link in page.QuerySelectorAll("link[rel~=alternate][href]"))
        {
            var type = link.GetAttribute("type")?.ToLowerInvariant();
            if (type is "application/rss+xml" or "application/atom+xml"
                && link.GetAttribute("title")?.Contains("comments", StringComparison.OrdinalIgnoreCase) != true
                && Uri.TryCreate(address, link.GetAttribute("href"), out var uri) && uri.Scheme is "http" or "https")
                yield return uri;
        }
    }

    private sealed record Response(byte[] Bytes, Uri Address, string? ETag, string? LastModified, bool Unchanged);

    private async Task<Response?> GetAsync(Uri uri, string? etag, string? lastModified, CancellationToken cancel)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            if (etag is not null) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
            if (lastModified is not null) request.Headers.TryAddWithoutValidation("If-Modified-Since", lastModified);
            using var response = await _http.SendAsync(request, cancel);
            var final = response.RequestMessage?.RequestUri ?? uri;
            if (response.StatusCode == HttpStatusCode.NotModified) return new Response([], final, etag, lastModified, true);
            if (!response.IsSuccessStatusCode) throw new FeedException($"The website answered with an error ({(int)response.StatusCode}).");
            return new Response(await response.Content.ReadAsByteArrayAsync(cancel), final, response.Headers.ETag?.ToString(),
                response.Content.Headers.LastModified?.ToString("R"), false);
        }
        catch (HttpRequestException) { return null; }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return null; }
    }
}
