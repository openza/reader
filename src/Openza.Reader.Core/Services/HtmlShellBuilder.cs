using Openza.Reader.Models;
using System.Net;
using System.Security.Cryptography;

namespace Openza.Reader.Services;

public sealed class HtmlShellBuilder
{
    private readonly string _readerCss;
    private readonly string _prismCss;
    private readonly string _prismJs;

    public HtmlShellBuilder()
    {
        _readerCss = ReadAsset("reader.css");
        _prismCss = ReadAsset("prism.css");
        _prismJs = ReadAsset("prism.js");
    }

    public string Build(MarkdownRenderResult result, string documentName, string readerTheme, bool allowRemoteImages,
        string? appScript = null,
        string? appStyle = null, string? pageNote = null, bool localImages = true)
    {
        var note = pageNote is null ? "" : $"<p class=\"openza-note\">{WebUtility.HtmlEncode(pageNote)}</p>";
        var title = WebUtility.HtmlEncode(result.Title ?? documentName);
        var theme = WebUtility.HtmlEncode(readerTheme);
        // A web article may never show a file from this computer.
        var imgSrc = (localImages ? "file: " : "") + (allowRemoteImages ? "http: https: data:" : "data:");
        // Only the app's own script runs; nothing written into a document can.
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        return $$"""
            <!doctype html>
            <html lang="en" data-reader-theme="{{theme}}">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src {{imgSrc}}; style-src 'unsafe-inline'; script-src 'nonce-{{nonce}}'; font-src data:; navigate-to 'none';">
              <title>{{title}}</title>
              <style>
              {{_readerCss}}
              {{_prismCss}}
              {{appStyle}}
              </style>
            </head>
            <body>
              <main class="markdown-body">{{note}}
            {{result.HtmlBody}}
              </main>
              <script nonce="{{nonce}}">
              {{_prismJs}}
              Prism.highlightAll();
              {{appScript}}
              </script>
            </body>
            </html>
            """;
    }

    private static string ReadAsset(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        return File.Exists(path)
            ? File.ReadAllText(path)
            : string.Empty;
    }
}
