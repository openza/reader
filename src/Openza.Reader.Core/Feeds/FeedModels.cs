namespace Openza.Reader.Feeds;

/// <summary>A website the reader follows.</summary>
public sealed class Feed
{
    public string Id { get; set; } = "";
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string? ETag { get; set; }
    public string? LastModified { get; set; }
}

public sealed class Article
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>The article on its website, or empty when the feed gives none.</summary>
    public string Link { get; set; } = "";
    public DateTimeOffset Published { get; set; }
    public string Summary { get; set; } = "";
    /// <summary>Already cleaned: nothing here can run or reach a local file.</summary>
    public string Html { get; set; } = "";
    /// <summary>The feed itself calls <see cref="Html"/> a summary, however long it is.</summary>
    public bool SummaryOnly { get; set; }
    /// <summary>The whole article as read from its website, cleaned the same way. Null until fetched.</summary>
    public string? FullHtml { get; set; }
    public bool Read { get; set; }
}

public sealed record ParsedFeed(string Title, IReadOnlyList<Article> Articles);
