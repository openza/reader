# Privacy Policy

Openza Reader is a local reading app for Markdown files and web feeds, on Windows and Linux.

## Data Collection

Openza Reader does not collect, sell, or transmit personal data to Openza.

The app opens Markdown files selected by the user, renders them locally, and stores WebView2 runtime data in the app's local Windows package storage. That storage is managed by Windows and WebView2.

## Network Access

Markdown documents may reference remote images or links. If a document contains a remote image URL, WebView2 may request that image from the remote server so the document can render as authored. External web links open in the user's default browser.

If you type an address under Add feed, Openza Reader contacts that website to look for a feed, even if you then cancel. For a feed you add, it contacts the website again when the app is open, about every 30 minutes, to look for new articles. When you open an article for which the feed sends only a headline, a summary or a short text (under 1,500 characters), Openza Reader requests the article's web page, without cookies, to show the whole text. Pictures in an article are requested from their servers, unless remote images are blocked in Settings. The feed list, articles and read marks are kept on this computer only.

Openza Reader does not send Markdown file contents to Openza services.

## Local Files

Local images referenced by Markdown are loaded from paths relative to the opened Markdown file. The app does not upload local files.

## Contact

For privacy questions, open an issue at:

https://github.com/openza/reader/issues
