using Xunit;
using Openza.Reader.Services;

namespace Openza.Reader.Tests;

public sealed class DocumentSafetyTests
{
    [Fact]
    public void Page_note_is_shown_as_plain_text()
    {
        var result = new MarkdownRenderer().Render("# Title", Path.Combine(Path.GetTempPath(), "a.md"));
        var html = new HtmlShellBuilder().Build(result, "a.md", "light", allowRemoteImages: true, pageNote: "2 words <b>");
        Assert.Contains("<p class=\"openza-note\">2 words &lt;b&gt;</p>", html);
    }

    [Fact]
    public void Attribute_syntax_cannot_add_script_handlers()
    {
        var html = new MarkdownRenderer().Render(
            "# Hi {onclick=alert(1)}\n\n![x](a.png){onerror=alert(2)}\n\n[a](https://example.org){onmouseover=alert(3)}",
            Path.Combine(Path.GetTempPath(), "a.md")).HtmlBody;

        // The braces may be left as visible text, but never as attributes of an element.
        Assert.DoesNotMatch("<[^>]*\\son[a-z]+=", html);
    }

    [Fact]
    public void Only_scripts_carrying_the_page_nonce_may_run()
    {
        var result = new MarkdownRenderer().Render("# Title", Path.Combine(Path.GetTempPath(), "a.md"));
        var html = new HtmlShellBuilder().Build(result, "a.md", "light", allowRemoteImages: true);

        Assert.Contains("script-src 'nonce-", html);
        Assert.DoesNotContain("script-src 'unsafe-inline'", html);
    }
}
