using Markdig;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Parsers.Inlines;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace ShellDocs.Markdown;

/* GitHub alerts: a top-level blockquote whose first line is only `[!NOTE]`, `[!TIP]`,
   `[!IMPORTANT]`, `[!WARNING]` or `[!CAUTION]` (any case) renders as a callout with the
   same markup as the <Callout> component. Any other blockquote is left alone. */
public sealed class AlertExtension : IMarkdownExtension
{
    // Callout.razor.css is compiled with this fixed scope (ShellDocs.Components.csproj),
    // so plain HTML that carries it gets the component's styles.
    public const string CalloutCssScope = "shelldocs-callout";

    public void Setup(MarkdownPipelineBuilder pipeline)
    {
        if (!pipeline.InlineParsers.Contains<AlertMarkerParser>()
            && !pipeline.InlineParsers.InsertBefore<LinkInlineParser>(new AlertMarkerParser()))
            pipeline.InlineParsers.Insert(0, new AlertMarkerParser());
    }

    public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
    {
        if (renderer is HtmlRenderer html && !html.ObjectRenderers.Contains<AlertQuoteRenderer>())
        {
            if (!html.ObjectRenderers.Replace<QuoteBlockRenderer>(new AlertQuoteRenderer()))
                html.ObjectRenderers.Insert(0, new AlertQuoteRenderer());
        }
    }

    internal static readonly object KindKey = new();

    internal sealed record AlertKind(string Marker, string Title, string Variant, string Icon);

    private static readonly Dictionary<string, AlertKind> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NOTE"] = new("note", "Note", "info", Icons.Info),
        ["TIP"] = new("tip", "Tip", "tip", Icons.Lightbulb),
        ["IMPORTANT"] = new("important", "Important", "info", Icons.Info),
        ["WARNING"] = new("warning", "Warning", "warning", Icons.TriangleAlert),
        ["CAUTION"] = new("caution", "Caution", "danger", Icons.CircleX),
    };

    // Consumes `[!KIND]` and the rest of its line, and tags the enclosing blockquote.
    private sealed class AlertMarkerParser : InlineParser
    {
        public AlertMarkerParser() => OpeningCharacters = new[] { '[' };

        public override bool Match(InlineProcessor processor, ref StringSlice slice)
        {
            if (processor.Block is not ParagraphBlock paragraph
                || paragraph.Parent is not QuoteBlock quote
                || quote.Parent is not MarkdownDocument
                || quote.Count == 0 || quote[0] != paragraph
                || paragraph.Inline?.FirstChild is not null
                || quote.GetData(KindKey) is not null)
                return false;

            var saved = slice;
            if (slice.PeekChar() != '!') return false;
            slice.SkipChar();
            var c = slice.NextChar();
            var start = slice.Start;
            while (c.IsAlpha()) c = slice.NextChar();
            if (c != ']' || slice.Start == start) { slice = saved; return false; }
            var name = slice.Text.Substring(start, slice.Start - start);
            if (!Kinds.TryGetValue(name, out var kind)) { slice = saved; return false; }

            // The marker has to be alone on its line, as on GitHub.
            c = slice.NextChar();
            while (c is ' ' or '\t') c = slice.NextChar();
            if (c == '\n') slice.SkipChar();
            else if (!(c == '\0' && slice.IsEmpty && quote.Count > 1)) { slice = saved; return false; }

            quote.SetData(KindKey, kind);
            return true;
        }
    }

    private sealed class AlertQuoteRenderer : QuoteBlockRenderer
    {
        protected override void Write(HtmlRenderer renderer, QuoteBlock obj)
        {
            if (obj.GetData(KindKey) is not AlertKind kind || !renderer.EnableHtmlForBlock)
            {
                base.Write(renderer, obj);
                return;
            }

            var s = CalloutCssScope;
            renderer.EnsureLine();
            renderer.Write($"<div class=\"callout callout-{kind.Variant}\" data-shelldocs-alert=\"{kind.Marker}\" {s}>");
            renderer.Write($"<span class=\"callout-icon\" aria-hidden=\"true\" {s}>{kind.Icon}</span>");
            renderer.Write($"<div class=\"callout-body\" {s}><div class=\"callout-title\" {s}>{kind.Title}</div>");
            renderer.WriteLine($"<div class=\"callout-content\" {s}>");
            var savedImplicitParagraph = renderer.ImplicitParagraph;
            renderer.ImplicitParagraph = false;
            foreach (var child in obj)
            {
                // The marker's own paragraph, when nothing followed it on that line.
                if (child is ParagraphBlock { Inline.FirstChild: null }) continue;
                renderer.Write(child);
            }
            renderer.ImplicitParagraph = savedImplicitParagraph;
            renderer.EnsureLine();
            renderer.WriteLine("</div></div></div>");
        }
    }

    // Lucide icons, as ShellIcons renders them in Callout.
    private static class Icons
    {
        private const string Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"24\" height=\"24\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\" aria-hidden=\"true\">";
        public const string Info = Svg + "<circle cx=\"12\" cy=\"12\" r=\"10\" /><path d=\"M12 16v-4\" /><path d=\"M12 8h.01\" /></svg>";
        public const string Lightbulb = Svg + "<path d=\"M15 14c.2-1 .7-1.7 1.5-2.5 1-.9 1.5-2.2 1.5-3.5A6 6 0 0 0 6 8c0 1 .2 2.2 1.5 3.5.7.7 1.3 1.5 1.5 2.5\" /><path d=\"M9 18h6\" /><path d=\"M10 22h4\" /></svg>";
        public const string TriangleAlert = Svg + "<path d=\"m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3\" /><path d=\"M12 9v4\" /><path d=\"M12 17h.01\" /></svg>";
        public const string CircleX = Svg + "<circle cx=\"12\" cy=\"12\" r=\"10\" /><path d=\"m15 9-6 6\" /><path d=\"m9 9 6 6\" /></svg>";
    }
}

public static class AlertExtensionMethods
{
    public static MarkdownPipelineBuilder UseShellDocsAlerts(this MarkdownPipelineBuilder pipeline)
    {
        pipeline.Extensions.AddIfNotAlready<AlertExtension>();
        return pipeline;
    }
}
