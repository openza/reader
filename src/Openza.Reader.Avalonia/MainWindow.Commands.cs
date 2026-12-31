using Avalonia.Controls;
using Avalonia.Input;
using FluentIcons.Avalonia;
using FluentIcons.Common;
using Openza.Reader.Settings;

namespace Openza.Reader.Avalonia;

public sealed partial class MainWindow
{
    private readonly List<(AppCommand Command, Button Button)> _barButtons = [];
    private Button? _viewButton;
    private Button? _backButton;

    private IReadOnlyList<AppCommand> Commands() =>
    [
        new("Show or hide the sidebar", Symbol.PanelLeft, Place.BarLeft, () => Do(ToggleSidebar)) { Gesture = "Ctrl+B" },
        new("Open a Markdown file", Symbol.FolderOpen, Place.BarLeft, PickFileAsync) { Gesture = "Ctrl+O" },

        new("Search", Symbol.Search, Place.BarRight, () => Do(ShowFind)) { Gesture = "Ctrl+F", NeedsDocument = true },
        new("Open in editor", Symbol.Edit, Place.BarRight, OpenInEditorAsync) { Gesture = "Ctrl+E", NeedsDocument = true, FileOnly = true },
        new("Open in browser", Symbol.Globe, Place.BarRight, () => Do(OpenOriginal)) { ArticleOnly = true },

        new("Reload", Symbol.ArrowClockwise, Place.MoreMenu, ReloadAsync) { NeedsDocument = true, FileOnly = true },
        new("Add feed", Symbol.Add, Place.MoreMenu, AddFeedAsync),
        new("Settings", Symbol.Settings, Place.MoreMenu, () => Do(ShowSettings)) { LineBefore = true },
        new("About", Symbol.Info, Place.MoreMenu, () => Do(ShowAbout))
    ];

    private static Task Do(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    private void BuildCommandBar()
    {
        var commands = Commands();

        _backButton = BarButton("Back to the document (Esc)", Symbol.ArrowLeft);
        _backButton.Click += (_, _) => ClosePage();
        LeftCommands.Children.Add(_backButton);

        foreach (var command in commands.Where(c => c.Place is Place.BarLeft or Place.BarRight))
        {
            var tip = command.Gesture is null ? command.Title : $"{command.Title} ({command.Gesture})";
            var button = BarButton(tip, command.Icon);
            button.Click += async (_, _) => await command.Run();
            (command.Place == Place.BarLeft ? LeftCommands : RightCommands).Children.Add(button);
            _barButtons.Add((command, button));
        }

        _viewButton = ReadingButton();
        RightCommands.Children.Add(_viewButton);
        RightCommands.Children.Add(MenuButton("More", Symbol.MoreHorizontal, commands.Where(c => c.Place == Place.MoreMenu).ToList()));
    }

    private bool Offered(AppCommand command) =>
        (!command.NeedsDocument || DocumentHost.IsVisible)
        && (!command.FileOnly || _feed is null)
        && (!command.ArticleOnly || DocumentHost.IsVisible && _article?.Article.Link.Length > 0);

    private static Button BarButton(string name, Symbol icon)
    {
        var button = new Button { Content = new SymbolIcon { Symbol = icon, FontSize = 18 } };
        button.Classes.Add("quiet");
        ToolTip.SetTip(button, name);
        global::Avalonia.Automation.AutomationProperties.SetName(button, name);
        return button;
    }

    private Button MenuButton(string name, Symbol icon, IReadOnlyList<AppCommand> commands)
    {
        var button = BarButton(name, icon);
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var items = new List<(AppCommand Command, MenuItem Item)>();
        foreach (var command in commands)
        {
            if (command.LineBefore) flyout.Items.Add(new Separator());
            var item = new MenuItem { Header = command.Title };
            if (command.Gesture is not null) item.InputGesture = KeyGesture.Parse(command.Gesture);
            item.Click += async (_, _) => await command.Run();
            flyout.Items.Add(item);
            items.Add((command, item));
        }

        // What can be chosen is worked out as the menu opens.
        flyout.Opening += (_, _) =>
        {
            foreach (var (command, item) in items)
            {
                item.IsVisible = Offered(command);
            }
        };
        button.Flyout = flyout;
        return button;
    }

    private void UpdateCommandBar()
    {
        foreach (var (command, button) in _barButtons)
            button.IsVisible = Offered(command);
        if (_viewButton is not null) _viewButton.IsVisible = DocumentHost.IsVisible;
        if (_backButton is not null) _backButton.IsVisible = Page.IsVisible;
    }
}
