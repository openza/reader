# Openza Reader Agent Notes

Also follow the shared Openza guidance in `../AGENTS.md`. Keep this file limited to Reader-specific constraints and commands.

Openza Reader is a Windows-first, read-only reader for Markdown files and RSS/Atom feeds.

## Product Constraints
- Keep the app read-only. Do not add editing, sync, accounts, plugins, AI features, tabs, export, Mermaid, or math rendering in V1.
- Treat Markdown files and feeds as untrusted input. Feed HTML is sanitized before it is stored, and an article page may not load local files.
- Feeds and read marks stay on this computer.
- Keep remote assets explicit and local app assets bundled; no CDN dependencies.
- Follow the Openza Avalonia look (Fluent 2, flat, quiet) and system theme and High Contrast behavior.

## Desktop UI Direction
- Treat Openza Reader as a desktop document app, not a mobile-style centered card app. Use the available window space for start, recents, settings, about, and document-management surfaces.
- Avoid narrow centered panels for substantial surfaces. Prefer desktop-width layouts with clear regions, such as a left identity/action column and a flexible main content region, or a full settings/about page when content has multiple sections.
- Use dialogs only for small blocking decisions or compact information. Do not put multi-section settings, large link collections, recent-file lists, or other page-like experiences into cramped modal layouts.
- Settings should use grouped layouts: grouped sections, card-like rows, icons where helpful, descriptions, right-aligned controls on wide layouts, and stacked controls on narrow layouts.
- About should feel like a native desktop app identity surface: app icon/name/version, concise purpose, and structured icon rows for documentation, source, issues, security, license, and notices. Avoid loose hyperlink lists.
- Empty states should include a clear primary action and use the rest of the page for useful recovery or continuation content, especially recent files.
- Reading surfaces may center document controls around the reading column when it improves calm focus. App-management workspaces such as Settings, About, and Recents should remain left-aligned and structured like native desktop pages.
- Before finalizing UI changes, check the same surface at full desktop width, portrait/narrow width, and High Contrast. Watch for wasted space, clipped text, duplicated titles, hidden exits, and toolbar/stat/title overlap.

## Technical Defaults
- .NET 10 LTS
- Avalonia 12 with the Fluent 2 theme
- Avalonia.Controls.WebView (WebView2 on Windows, WebKitGTK on Linux)
- Markdig
- MSIX-first packaging on Windows (`scripts/windows/package-msix.ps1`)

## Project Structure
- `src/Openza.Reader.Avalonia/` holds the app: window, commands, reading page script and style, and platform services.
- `src/Openza.Reader.Core/` holds Markdown rendering, HTML generation, TOC extraction, settings, and security-sensitive content handling.
- `src/Openza.Reader.Tests/` holds renderer, navigation, settings, and security behavior tests.
- `src/Openza.Reader/` is the earlier WinUI app, kept until 1.2.0 is released. It still holds the shared icons and reading page assets; do not add features to it.
- Keep package outputs, signing material, generated screenshots, and local test files out of git.

## Security And Public Hygiene
- This is a public open-source repo. Do not commit local Markdown samples with private data, package outputs, certificates, Store-private metadata, logs, or user-specific paths.
- Markdown is untrusted input. Keep raw HTML disabled in V1 unless the product decision changes with sanitizer tests.
- Keep renderer security tests close to any Markdown/WebView2 navigation change.
- Run `gitleaks detect --source . --verbose` before commit-readiness, PRs, or public-release checks.

## Verification
- Run `dotnet restore src/Openza.Reader.Tests/Openza.Reader.Tests.csproj`.
- Run `dotnet test src/Openza.Reader.Tests/Openza.Reader.Tests.csproj -c Release --no-restore`.
- Run `dotnet build src/Openza.Reader.Avalonia/Openza.Reader.Avalonia.csproj -c Release`.
- On Windows, build the MSIX with `scripts/windows/package-msix.ps1`.
