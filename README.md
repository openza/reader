# Openza Reader

[![CI](https://github.com/openza/reader/actions/workflows/ci.yml/badge.svg)](https://github.com/openza/reader/actions/workflows/ci.yml)

Openza Reader is a read-only reader for Markdown files and RSS/Atom feeds, built with Avalonia, with a portable rendering and security core. It draws the reading page with WebView2 on Windows and the system WebKitGTK on Linux.

> Status: Openza Reader is live on the Microsoft Store. Developers can also build and run it from source.

| App | Platform | Status |
| --- | --- | --- |
| `Openza.Reader.Avalonia` | Windows | The app from Store version 1.2.0 on, shipped as MSIX |
| `Openza.Reader.Avalonia` | Linux | [Snap Store](https://snapcraft.io/openza-reader), and `.deb` and `.rpm` on `packages.openza.org` |
| `Openza.Reader` | Windows | The earlier WinUI 3 app (Store versions up to 1.1.x), kept until 1.2.0 is out |

User guide: [openza.org/reader](https://openza.org/reader/)

Install: [Microsoft Store](https://apps.microsoft.com/detail/9NNPMN0JSSW5?hl=en-us&gl=IN) (Windows), [Snap Store](https://snapcraft.io/openza-reader) (Linux)

Next Store update: `1.2.0` ([release notes](docs/release-notes/v1.2.0.md)).

## V1 Scope

- Open Markdown files by double-click, drag and drop, or file picker
- Render GitHub-style Markdown with Markdig
- Disable raw HTML in Markdown input
- Highlight fenced code blocks with bundled Prism-compatible assets
- Show a table of contents from document headings
- Search with an explicit toolbar button backed by WebView2's native Find API
- Switch between Preview, Raw, and Side by side read-only view modes
- Choose reader theme, remote image policy, and default view mode in Settings
- Follow websites through their RSS or Atom feeds: article list, unread marks and reading, kept on this computer; summary-only articles are read from their web page
- Open recent files from the empty state
- Change text size, copy selected text, reload, and open the current file with an installed Markdown editor through Windows
- Auto reload changed files with debounce
- Ship as MSIX with Markdown file associations

## Requirements

- Windows 10 22H2 or later (x64), or Linux with WebKitGTK 4.1
- .NET 10 SDK
- For the Windows package: the Windows 10/11 SDK (MakeAppx and MakePri)

## Development

```bash
dotnet test src/Openza.Reader.Tests/Openza.Reader.Tests.csproj -c Release
dotnet run --project src/Openza.Reader.Avalonia/Openza.Reader.Avalonia.csproj -- README.md
```

On Ubuntu, install the SDK and web view first:

```bash
sudo apt install dotnet-sdk-10.0 libwebkit2gtk-4.1-0
```

Build the Store package on Windows:

```powershell
./scripts/windows/package-msix.ps1
```

On Windows the app draws its window without the graphics card, which uses much less memory. Set `OPENZA_READER_RENDER=gpu` to turn the graphics card on.

Build the Linux packages (needs `nfpm` and `gpg`):

```bash
bash packaging/linux/build-linux-packages.sh
```

They are published to `packages.openza.org`, which Openza Reader shares with Openza Tasks, by the publishing workflow in [openza/tasks](https://github.com/openza/tasks/blob/main/docs/linux-packages-release.md).

See [docs/store-submission.md](docs/store-submission.md) for release and Store maintenance notes.

GitHub Releases record source snapshots and release notes. Microsoft Store remains the trusted public install and update channel.

## Security Posture

Markdown is rendered as untrusted content. Raw HTML is disabled, generated documents use a restrictive app-owned shell, app navigation is intercepted, and external links open through the platform shell instead of inside the embedded WebView. The page can only send the app a fixed set of short commands (keyboard shortcuts and Copy). Remote images can be blocked from Settings.

See [SECURITY.md](SECURITY.md) and [docs/security.md](docs/security.md) for reporting and implementation details.

## Contributing

Contributions are welcome while the project stays focused on the V1 reader scope. Start with [CONTRIBUTING.md](CONTRIBUTING.md), and please include test commands and screenshots for UI changes.

## License

The source code and documentation are available under the [MIT License](LICENSE). Openza names, logos, and official app icons are reserved brand assets; see [BRAND.md](BRAND.md).

Third-party dependency and bundled asset notes are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
