using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AngleSharp.Html.Parser;
using Ganss.Xss;

namespace Openza.Reader.Feeds;

/// <summary>Reads RSS 2.0, RSS 1.0 and Atom. Everything in a feed is untrusted.</summary>
public static partial class FeedParser
{
    public const int ArticleLimit = 200;
    private const int SummaryLength = 200;
    private static readonly XNamespace ContentModule = "http://purl.org/rss/1.0/modules/content/";

    /// <summary>Null when the bytes are not a feed, for example an ordinary web page.</summary>
    public static ParsedFeed? Parse(byte[] bytes, Uri address, DateTimeOffset now)
    {
        XDocument document;
        try
        {
            using var xml = XmlReader.Create(new MemoryStream(bytes),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 20_000_000 });
            document = XDocument.Load(xml);
        }
        catch (XmlException) { return null; }

        var root = document.Root;
        if (root is null || root.Name.LocalName is not ("rss" or "feed" or "RDF")) return null;
        var head = root.Name.LocalName == "feed" ? root : Child(root, "channel") ?? root;
        var items = root.Name.LocalName switch
        {
            "feed" => Children(root, "entry"),
            "RDF" => Children(root, "item"),
            _ => Children(head, "item")
        };

        var cleaner = Cleaner();
        var articles = items.Take(ArticleLimit).Select(item => Read(item, address, now, cleaner))
            .DistinctBy(a => a.Id).ToList();
        var title = Plain(Child(head, "title")?.Value);
        return new ParsedFeed(title.Length > 0 ? title : address.Host, articles);
    }

    private static Article Read(XElement item, Uri address, DateTimeOffset now, HtmlSanitizer cleaner)
    {
        var guid = (Child(item, "guid") ?? Child(item, "id"))?.Value.Trim();
        var links = Children(item, "link").ToList();
        var href = links.FirstOrDefault(l => l.Attribute("href") is not null && (string?)l.Attribute("rel") is null or "alternate")
            ?.Attribute("href")?.Value ?? links.FirstOrDefault(l => l.Value.Trim().Length > 0)?.Value;
        // Some feeds give the page only as the item's own identifier.
        if (string.IsNullOrWhiteSpace(href) && Child(item, "guid") is { } id && (string?)id.Attribute("isPermaLink") != "false")
            href = id.Value;
        var link = Web(href, address);

        var body = item.Element(ContentModule + "encoded") ?? Child(item, "content", address: false)
            ?? Child(item, "description") ?? Child(item, "summary");
        var raw = body is null ? "" : Markup(body);
        var html = cleaner.Sanitize(raw, (link ?? address).AbsoluteUri);

        var title = Plain(Child(item, "title")?.Value);
        var date = Date((Child(item, "pubDate") ?? Child(item, "published") ?? Child(item, "date") ?? Child(item, "updated"))?.Value);
        var text = Text(html);
        if (title.Length == 0) title = text.Length > 80 ? text[..80].TrimEnd() + "…" : text.Length > 0 ? text : "Untitled";

        return new Article
        {
            Id = !string.IsNullOrEmpty(guid) ? guid : link?.AbsoluteUri ?? Hash(title + date?.ToString("O")),
            Title = title,
            Link = link?.AbsoluteUri ?? "",
            // A date in the future would keep an article at the top for ever.
            Published = date is { } d && d <= now ? d : now,
            Summary = text.Length > SummaryLength ? text[..SummaryLength] : text,
            Html = html,
            SummaryOnly = body?.Name.LocalName == "summary"
        };
    }

    // Atom can carry XHTML as real elements; everything else is HTML written as text.
    private static string Markup(XElement element)
    {
        if ((string?)element.Attribute("type") == "xhtml")
        {
            var copy = new XElement(element);
            foreach (var part in copy.DescendantsAndSelf())
            {
                part.Name = part.Name.LocalName;
                part.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
            }
            return string.Concat(copy.Nodes());
        }

        return (string?)element.Attribute("type") == "text" ? WebUtility.HtmlEncode(element.Value) : element.Value;
    }

    internal static HtmlSanitizer Cleaner()
    {
        var cleaner = new HtmlSanitizer();
        foreach (var tag in new[] { "form", "input", "button", "select", "textarea", "style" }) cleaner.AllowedTags.Remove(tag);
        // The publisher's own styling would fight the reading theme.
        foreach (var name in new[] { "style", "class", "id", "name", "color", "bgcolor", "background", "face" })
            cleaner.AllowedAttributes.Remove(name);
        cleaner.AllowedSchemes.Clear();
        cleaner.AllowedSchemes.Add("http");
        cleaner.AllowedSchemes.Add("https");
        cleaner.AllowedSchemes.Add("mailto");
        return cleaner;
    }

    private static XElement? Child(XElement parent, string name, bool address = true) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName == name
            // media:content is a picture or film, not the article's text.
            && (address || e.Name.NamespaceName is "" or "http://www.w3.org/2005/Atom"));

    private static IEnumerable<XElement> Children(XElement parent, string name) =>
        parent.Elements().Where(e => e.Name.LocalName == name);

    private static Uri? Web(string? value, Uri address) =>
        !string.IsNullOrWhiteSpace(value) && Uri.TryCreate(address, value.Trim(), out var uri) && uri.Scheme is "http" or "https"
            ? uri
            : null;

    internal static string Text(string html) =>
        html.Length == 0 ? "" : Spaces().Replace(new HtmlParser().ParseDocument(
            BlockEnd().Replace(html, "$0 ")).Body?.TextContent ?? "", " ").Trim();

    private static string Plain(string? value) =>
        Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(value ?? "", "")), " ").Trim();

    internal static DateTimeOffset? Date(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        // RSS dates often name the zone in letters, which the parser does not know.
        var text = Zone().Replace(value.Trim(), m => m.Value.Trim() switch
        {
            "EST" => " -05:00", "EDT" => " -04:00", "CST" => " -06:00", "CDT" => " -05:00",
            "MST" => " -07:00", "MDT" => " -06:00", "PST" => " -08:00", "PDT" => " -07:00",
            "BST" => " +01:00", "IST" => " +05:30", _ => " +00:00"
        });
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)) return date;
        // A wrong weekday name makes the whole date unreadable; try without it.
        var comma = text.IndexOf(',');
        return comma >= 0 && DateTimeOffset.TryParse(text[(comma + 1)..], CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out date) ? date : null;
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..24].ToLowerInvariant();

    [GeneratedRegex("<[^>]+>")] private static partial Regex Tags();
    [GeneratedRegex("</(p|div|h[1-6]|li|blockquote|tr)>|<br ?/?>", RegexOptions.IgnoreCase)] private static partial Regex BlockEnd();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\s(GMT|UT|UTC|Z|EST|EDT|CST|CDT|MST|MDT|PST|PDT|BST|IST)$")] private static partial Regex Zone();
}
