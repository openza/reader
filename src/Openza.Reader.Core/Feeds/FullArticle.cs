using AngleSharp.Html.Parser;

namespace Openza.Reader.Feeds;

/// <summary>For feeds that send only a headline or summary: the article is read from its own web page.</summary>
public static class FullArticle
{
    // Longer than this is taken to be the whole article already.
    private const int ShortText = 1500;

    public static bool Wanted(Article article) =>
        article.FullHtml is null && article.Link.Length > 0
        && (article.SummaryOnly || FeedParser.Text(article.Html).Length < ShortText);

    /// <summary>The article's text from its page, cleaned; null when it adds nothing to what the feed sent.</summary>
    public static string? Extract(Stream page, Uri address, Article article)
    {
        var found = new SmartReader.Reader(address.AbsoluteUri, page).GetArticle();
        if (!found.IsReadable || string.IsNullOrWhiteSpace(found.Content)) return null;

        var html = FeedParser.Cleaner().Sanitize(found.Content, address.AbsoluteUri);
        var body = new HtmlParser().ParseDocument(html).Body!;
        // Menus and side columns sometimes come along with the text.
        foreach (var extra in body.QuerySelectorAll("nav, aside, footer").ToList()) extra.Remove();
        foreach (var skip in body.QuerySelectorAll("a[href*='#']")
                     .Where(a => a.TextContent.Trim().StartsWith("Skip to ", StringComparison.OrdinalIgnoreCase)).ToList())
            skip.Remove();
        // The title is already shown above the article.
        var heading = body.QuerySelector("h1, h2");
        if (heading is not null && string.Equals(heading.TextContent.Trim(), article.Title, StringComparison.OrdinalIgnoreCase))
            heading.Remove();
        html = body.InnerHtml;

        var had = FeedParser.Text(article.Html).Length;
        return FeedParser.Text(html).Length > had + 200 ? html : null;
    }
}
