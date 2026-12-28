# Security Model

Openza Reader renders local Markdown files that may come from downloads, repositories, or email attachments. The renderer must assume hostile input.

## V1 Rules

- Raw HTML parsing is disabled in Markdig.
- Generated HTML is wrapped in an app-owned document shell.
- Bundled scripts are limited to Prism-compatible code highlighting and small reader behavior.
- The page can send the app only a fixed set of short commands (keyboard shortcuts and Copy) from the app's own script. Unknown messages do nothing.
- Windows (WebView2) and Linux (WebKitGTK) load the same app-owned document shell through Avalonia.Controls.WebView.
- Markdown attribute syntax (`{...}`) is disabled, so a document cannot add attributes or event handlers to the page.
- JavaScript and script dialogs from document content are blocked by disabling raw HTML and by using a restrictive generated shell.
- Navigation is intercepted:
  - `#heading` anchors stay inside the document.
  - `http`, `https`, and `mailto` open externally.
  - `javascript:`, arbitrary `file:`, and unknown schemes are blocked.
- Local images resolve relative to the opened Markdown file.
- Remote images are controlled by the user setting and can be blocked for privacy.
- If WebView2 Runtime is missing or broken on Windows, preview rendering cannot start. The app shows a user-facing error with the official WebView2 Runtime install/repair link instead of failing silently.
- The Linux build requires the system WebKitGTK 4.1 runtime and does not bundle Chromium.

## Future HTML Compatibility

If raw HTML support is added later, it must be allowlist-sanitized before entering the WebView. The allowlist should start with README-safe tags such as `details`, `summary`, `kbd`, `br`, `sub`, `sup`, and restricted `img` attributes. It must block scripts, event handlers, forms, iframes, embedded objects, and arbitrary styles.
