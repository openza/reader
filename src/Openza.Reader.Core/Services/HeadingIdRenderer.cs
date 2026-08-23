using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace Openza.Reader.Services;

public sealed class HeadingIdRenderer : HtmlObjectRenderer<HeadingBlock>
{
    protected override void Write(HtmlRenderer renderer, HeadingBlock obj)
    {
        renderer.EnsureLine();
        renderer.Write("<h").Write(obj.Level.ToString(System.Globalization.CultureInfo.InvariantCulture));
        renderer.WriteAttributes(obj);
        renderer.Write(">");
        renderer.WriteLeafInline(obj);
        renderer.Write("</h").Write(obj.Level.ToString(System.Globalization.CultureInfo.InvariantCulture)).WriteLine(">");
    }
}
