using Avalonia.Controls;

namespace Openza.Reader.Avalonia.Views;

public sealed partial class ReaderEmptyView : UserControl
{
    public event EventHandler? OpenRequested;
    public event EventHandler? ClearRequested;
    public event EventHandler? AddFeedRequested;
    public event Action<string>? FileRequested;

    public ReaderEmptyView()
    {
        InitializeComponent();
        OpenButton.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
        FeedButton.Click += (_, _) => AddFeedRequested?.Invoke(this, EventArgs.Empty);
        ClearButton.Click += (_, _) => ClearRequested?.Invoke(this, EventArgs.Empty);
        Files.SelectionChanged += (_, _) =>
        {
            if (Files.SelectedItem is RecentFile file) FileRequested?.Invoke(file.Path);
        };
    }

    public void SetRecent(IReadOnlyList<RecentFile> files)
    {
        Files.ItemsSource = files;
        Files.IsVisible = RecentHeader.IsVisible = files.Count > 0;
    }
}
