# Release Notes

## Next Release

Openza Reader `1.3.0` adds following websites through their RSS and Atom feeds.

- Release notes: [release-notes/v1.3.0.md](release-notes/v1.3.0.md)
- Store texts: [store-submission.md](store-submission.md)
- Released to everyone directly (no package flight).

Steps, in order. Publishing steps need the owner's OK.

1. Merge the version and text changes. CI builds, tests, and runs the Windows Store update check (from the live 1.2.0).
2. Check on a Windows PC: High Contrast, keyboard use, display scaling, double-click and drag from File Explorer, adding `devblogs.microsoft.com/dotnet` (should give the .NET blog's own feed), two windows, and settings kept after the update. Take the Store screenshots there (1366x768 or larger, made-up content).
3. Download the `unsigned-store-candidate-msix` artifact of the update check.
4. In Partner Center, upload the package and screenshots, update the description and "What's new", and submit.
5. When the Store shows 1.3.0, update an installed Reader and check it opens with its settings and recent files.
6. Tag `v1.3.0` and publish the GitHub release with the release notes.
7. Linux: publish the `.deb` and `.rpm` packages to packages.openza.org after checking them. The Snap waits for the Snap Store's review.
- GitHub Releases are source snapshots and release notes. Microsoft Store remains the trusted install and update channel.

## V1 Release Bar

The first public release is an MVP:

- MSIX package installs cleanly.
- `.md` and `.markdown` file associations work.
- File Explorer activation opens one window per file.
- Markdown rendering is safe and visually polished.
- TOC, search button, Preview/Raw/Side by side modes, recents, settings, zoom, copy selection, reload, external editor, and auto reload work.
- Unit tests pass.
- Manual smoke tests pass on Windows 10 22H2 and Windows 11.
- Release-blocking GitHub issues #13 and #16 are verified or explicitly deferred in release notes.

See [release-readiness-checklist.md](release-readiness-checklist.md) for the developer, smoke-test, and package validation checklist.

## Release Blockers From GitHub

- [#13](https://github.com/openza/reader/issues/13): Windows minimum version must match project, source manifest, generated package, README, website, and Store metadata.
- [#16](https://github.com/openza/reader/issues/16): release readiness checklist must be repeatable and current.

## Current Distribution

Openza Reader is live on the Microsoft Store:

- https://apps.microsoft.com/detail/9NNPMN0JSSW5?hl=en-us&gl=IN

Microsoft Store remains the trusted public install and update channel.

## Runtime And Platform Notes

- Supported OS target: Windows 10 22H2 (`10.0.19045.0`) or later, and Windows 11.
- Architecture: x64.
- The package is built self-contained by `scripts/windows/package-msix.ps1`.
- The reading page uses WebView2. Windows 11 normally includes the runtime; if it is not installed, the app shows an install link.

## Out Of Scope

- Direct winget publishing
- Direct-download self-signed installer distribution
- Paid code signing certificate automation
- Tabs
- Editing
- Export
- Mermaid
- Math rendering
- Plugins
- Sync or accounts
- AI features
