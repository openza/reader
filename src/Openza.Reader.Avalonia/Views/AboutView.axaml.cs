using Avalonia.Controls;
using Avalonia.Layout;

namespace Openza.Reader.Avalonia.Views;

public sealed partial class AboutView : UserControl
{
    private static readonly (string Title, string Detail, string Url)[] Entries =
    [
        ("Documentation", "Read guides and release notes", "https://openza.org/reader/"),
        ("Source repository", "View the project on GitHub", "https://github.com/openza/reader"),
        ("Report an issue", "Open bugs and feature requests", "https://github.com/openza/reader/issues"),
        ("Security policy", "Report vulnerabilities responsibly", "https://github.com/openza/reader/blob/main/SECURITY.md"),
        ("Third-party notices", "Licenses for bundled dependencies", "https://github.com/openza/reader/blob/main/THIRD-PARTY-NOTICES.md")
    ];

    public AboutView() : this("", _ => { }) { }

    public AboutView(string version, Action<string> open)
    {
        InitializeComponent();
        VersionText.Text = $"Version {version}";
        foreach (var (title, detail, url) in Entries)
        {
            var words = new StackPanel { Spacing = 2 };
            words.Children.Add(new TextBlock { Text = title });
            var sub = new TextBlock { Text = detail, FontSize = 12 };
            sub.Classes.Add("secondary");
            words.Children.Add(sub);
            var button = new Button
            {
                Content = words,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left
            };
            button.Click += (_, _) => open(url);
            Links.Children.Add(button);
        }
    }
}
