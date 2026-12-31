using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Openza.Reader.Feeds;

namespace Openza.Reader.Avalonia.Views;

/// <summary>Asks for a website, shows what was found there, and returns it when Add is pressed.</summary>
public sealed partial class AddFeedWindow : Window
{
    private readonly FeedClient _client;
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private CancellationTokenSource? _search;
    private FoundFeed? _found;
    private string _searched = "";

    public AddFeedWindow() : this(new FeedClient()) { }

    public AddFeedWindow(FeedClient client)
    {
        _client = client;
        InitializeComponent();
        Address.TextChanged += (_, _) =>
        {
            if ((Address.Text ?? "").Trim() == _searched) return;
            Reset();
            _typing.Stop();
            // Wait until it looks like an address before going to look.
            if (FeedClient.Normalize(Address.Text ?? "") is not null) _typing.Start();
        };
        _typing.Tick += async (_, _) => await FindAsync();
        // Enter looks straight away; once something is found it adds it.
        Address.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || _found is not null) return;
            e.Handled = true;
            await FindAsync();
        };
        AddButton.Click += (_, _) => Close(_found);
        CancelButton.Click += (_, _) => Close(null);
        Opened += (_, _) => Address.Focus();
        Closed += (_, _) => { _typing.Stop(); _search?.Cancel(); };
    }

    private void Reset()
    {
        _search?.Cancel();
        _searched = "";
        _found = null;
        Found.IsVisible = Status.IsVisible = AddButton.IsEnabled = false;
    }

    private async Task FindAsync()
    {
        _typing.Stop();
        var address = (Address.Text ?? "").Trim();
        if (address.Length == 0 || address == _searched) return;
        Reset();
        _searched = address;
        var search = _search = new CancellationTokenSource();
        Say("Looking…");
        try
        {
            var found = await Task.Run(() => _client.FindAsync(address, search.Token), search.Token);
            if (search != _search || search.IsCancellationRequested) return;
            _found = found;
            Status.IsVisible = false;
            FoundTitle.Text = found.Feed.Title;
            FoundLatest.Text = found.Feed.Articles.MaxBy(a => a.Published) is { } latest ? "Latest: " + latest.Title : "No articles yet";
            Found.IsVisible = AddButton.IsEnabled = true;
        }
        catch (OperationCanceledException) { }
        // Anything a strange website can cause ends here, with a plain sentence.
        catch (Exception exception)
        {
            if (search != _search || search.IsCancellationRequested) return;
            _searched = "";
            Say(exception is FeedException ? exception.Message : "This address could not be read.");
        }
    }

    private void Say(string text)
    {
        Status.Text = text;
        Status.IsVisible = true;
    }
}
