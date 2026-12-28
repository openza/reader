namespace Openza.Reader.Avalonia.Views;

public sealed record RecentFile(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
}
