using FluentIcons.Common;

namespace Openza.Reader.Avalonia;

/// <summary>Where a command is offered. Changing this one value moves it.</summary>
public enum Place { BarLeft, BarRight, MoreMenu }

public sealed record AppCommand(string Title, Symbol Icon, Place Place, Func<Task> Run)
{
    public string? Gesture { get; init; }
    public bool NeedsDocument { get; init; }
    public bool FileOnly { get; init; }
    public bool ArticleOnly { get; init; }
    public bool LineBefore { get; init; }
}
