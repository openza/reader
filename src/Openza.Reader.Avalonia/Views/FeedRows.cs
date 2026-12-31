using System.ComponentModel;
using Avalonia.Media;

namespace Openza.Reader.Avalonia.Views;

/// <summary>A line under Feeds in the sidebar: all unread, or one feed.</summary>
public sealed class FeedRow(string id, string title, int unread, int place = 0)
{
    // Dark enough for a white letter.
    private static readonly string[] Colours = ["#0F766E", "#7C3AED", "#B45309", "#1D4ED8", "#BE123C", "#4D7C0F"];

    public string Id => id;
    public string Title => title;
    public string Count => unread > 0 ? unread.ToString() : "";
    public bool IsAll => id.Length == 0;
    public bool IsFeed => !IsAll;
    public string Letter => title.Length > 0 ? System.Globalization.StringInfo.GetNextTextElement(title).ToUpperInvariant() : "?";
    public IBrush Colour => new SolidColorBrush(Color.Parse(Colours[place % Colours.Length]));
}

public sealed class ArticleRow(Openza.Reader.Feeds.Article article, string feedId, string source, string? day) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public Openza.Reader.Feeds.Article Article => article;
    public string FeedId => feedId;
    public string Source => source;
    public string? Day => day;
    public bool HasDay => day is not null;
    public string Time => article.Published.ToLocalTime().ToString("t");
    public string Title => article.Title;
    public string Summary => article.Summary;
    public bool HasSummary => article.Summary.Length > 0;
    public bool Unread => !article.Read;
    public bool Read => article.Read;

    public void Refresh()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Unread)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Read)));
    }

    public override string ToString() => $"{(Unread ? "Unread. " : "")}{Title}. {Source}, {Time}";
}
