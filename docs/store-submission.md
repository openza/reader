# Microsoft Store Release

Openza Reader is live on the Microsoft Store:

- https://apps.microsoft.com/detail/9NNPMN0JSSW5?hl=en-us&gl=IN

Store distribution avoids self-signed installer friction because Microsoft signs the submitted MSIX package and handles trusted install/update delivery.

## Partner Center Steps

These steps require the project owner's Microsoft Partner Center account:

1. Create or open a Partner Center developer account.
2. Reserve the app name `Openza Reader`.
3. On Windows, run `./scripts/windows/package-msix.ps1`. No signing certificate is needed; the Store signs the package.
4. Upload the `.msix` from `artifacts/msix/` in Partner Center.
5. A private test through a package flight (below) is optional.
6. Complete Store listing, age rating, pricing, privacy, and support fields.
7. Submit for certification.
8. After certification completes, verify the public Store listing and install path.

## Private Test With A Package Flight

A flight gives a new version only to the people you list, as a real Store update over the installed app.

1. In Partner Center, open the app, then **Package flights**, and create a flight with a new known user group holding the tester's Microsoft account email.
2. Upload the package to the flight and submit. It goes through certification like any submission.
3. On the tester's PC, signed in to the Store with that account, update Openza Reader. Check that settings and recent files are kept, double-click and drag files from File Explorer, and check scrolling and resizing.
4. To release, open the main submission, copy the packages from the flight and submit.
5. **Always delete the flight** (**Modify**, then **Delete**; up to 30 minutes), before or together with the public release. While it exists, its testers never get the main submission, so later updates do not reach them.
6. On the tester's PC, check that the Store offers the public version or a later one. After deleting a flight, testers are updated only by a version higher than theirs, so the public version must never be lower than the flight's.

A tester cannot go back to the older version through the Store. A fix needs a higher version number.

## Package Notes

- Target: Windows 10 22H2 and Windows 11.
- Minimum package version: `10.0.19045.0`.
- Next planned package version: `1.3.0.0`.
- Architecture: x64 for V1.
- Package type: MSIX built by `scripts/windows/package-msix.ps1`.
- Store signing: handled by Microsoft Store after submission.
- Runtime: build and package as self-contained for normal user installs.
- WebView2: the app shows an install/repair prompt if the Runtime is missing or broken.
- Local test signing keys such as `Openza.Reader_TemporaryKey.pfx` must never be committed.
- The identity in `packaging/windows/Package.appxmanifest` must stay the same so the update installs over the existing app.

## Store Listing

Short description:

```text
Read Markdown files and follow your favourite websites.
```

Description:

```text
Openza Reader is a simple place to read: your Markdown files, and new articles from websites you like.

Follow websites
Add a website and its new articles arrive in one list. Read them as clean pages, without the clutter around them. If a website sends only a short preview, Reader tries to get the whole article for you. No account is needed, and your list of websites stays on your computer.

Read your files
Open a file from File Explorer or drop it into the window. Jump between headings in the sidebar, search the page, and pick up again from your recent files. Reader never changes your files. When you want to edit one, open it in the editor you already use.

Make it comfortable
Read in a light, dark or sepia theme, and make the text larger or smaller.

It's also careful with content from other people: hidden code doesn't run, links open in your browser, and you choose in Settings whether pictures from the internet are loaded.
```

Keywords:

```text
markdown, reader, rss, feeds, news reader, readme, openza
```

Support URL:

```text
https://github.com/openza/reader/issues
```

Privacy policy URL:

```text
https://github.com/openza/reader/blob/main/PRIVACY.md
```

Website:

```text
https://openza.org/reader/
```

Category:

```text
Productivity
```

Price:

```text
Free
```

## Release Smoke Test

- Build the package with the script.
- Install it on a test PC without the Store version (sign it with `-CertificatePath` and a trusted test certificate), or through a package flight.
- Open the app from Start.
- Open `.md` and `.markdown` files from File Explorer.
- Confirm file association.
- Confirm drag and drop.
- Confirm TOC, search button, Preview/Raw/Side by side modes, settings persistence, recents, themes, remote image policy, zoom, copy, reload, and external editor actions.
- Confirm the packaged manifest uses `MinVersion="10.0.19045.0"`.
- Confirm uninstall removes the app cleanly.

## Store Release Notes For 1.3.0

```text
You can now follow websites in Openza Reader.

• Add a website and see its new articles in one list
• Read each article as a clean page
• When a website sends only a preview, Reader tries to get the whole article
• See what you have not read yet
• No account needed. Your list stays on your computer
```

## Store Release Notes For 1.2.0

```text
Openza Reader has a new, simpler look.

• A cleaner top bar, with text size, theme and view together under "Aa"
• A sidebar with your document's contents and recent files
• Dark and sepia themes now colour the whole window
• Your settings and recent files stay as they were

This update also fixes a security problem where a specially made Markdown file could run hidden code when opened.
```

## Store Release Notes For 1.1.0

```text
Openza Reader 1.1 improves the reading experience with Preview, Raw Markdown, and Side by side modes; visible toolbar labels; a Recent files screen; reader themes; document stats; focus mode; and polished Settings/About pages.

This release also improves privacy and release readiness with a remote image setting, stricter WebView2 runtime error handling, self-contained .NET build output, and updated public documentation.
```

## Store Release Notes For 1.1.1

```text
Openza Reader 1.1.1 fixes Markdown documents stored in Google Drive failing to render with an ERR_FILE_NOT_FOUND error.

This update also separates the development package identity from the Microsoft Store identity so local development can coexist safely with the installed Store app.
```

## References

- https://learn.microsoft.com/windows/apps/package-and-deploy/publish-first-app
- https://learn.microsoft.com/windows/msix/package/packaging-uwp-apps
- https://learn.microsoft.com/windows/apps/publish/publish-your-app/upload-app-packages
- https://learn.microsoft.com/windows/msix/package/sign-msix-package-guide
