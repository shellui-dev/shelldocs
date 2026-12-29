using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Helpers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace ShellDocs.Core;

/* Headings with the ids their tags render with. The id is the one Markdig's
   auto-identifier pass put on the HeadingBlock, so the TOC, search anchors and
   the heading itself can't disagree (`v0.4.1`, `cant-evaluate`, `tabs-1` for
   the second "Tabs"). ShellDocs.Markdown's HeadingExtractor reads through this. */
internal static class MarkdownHeadings
{
    // Enough of the render pipeline to find headings and number them the same way.
    internal static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UseAutoIdentifiers().Build();

    private static readonly Regex WhitespaceRun = new(@"\s+", RegexOptions.Compiled);

    public static IReadOnlyList<Heading> Read(string markdown) =>
        Read(Markdig.Markdown.Parse(FrontmatterParser.Parse(markdown ?? "").Body, Pipeline));

    public static IReadOnlyList<Heading> Read(MarkdownDocument document)
    {
        var blocks = document.Descendants<HeadingBlock>().ToList();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var block in blocks)
            if (block.TryGetAttributes()?.Id is { Length: > 0 } id) used.Add(id);

        var headings = new List<Heading>();
        foreach (var block in blocks)
        {
            var text = WhitespaceRun.Replace(ExtractText(block.Inline), " ").Trim();
            if (text.Length == 0) continue;

            var attributes = block.GetAttributes();
            /* A custom pipeline without UseAutoIdentifiers: give the block an id the
               way Markdig would, on its attributes, so the rendered tag carries it too. */
            if (string.IsNullOrEmpty(attributes.Id)) attributes.Id = Unique(Slug(text), used);

            headings.Add(new Heading(block.Level, text, attributes.Id));
        }

        return headings;
    }

    private static string Slug(string text)
    {
        var slug = LinkHelper.Urilize(text, allowOnlyAscii: true);
        return slug.Length == 0 ? "section" : slug;
    }

    // Markdig's duplicate numbering: setup, setup-1, setup-2.
    private static string Unique(string slug, HashSet<string> used)
    {
        var id = slug;
        for (var i = 1; !used.Add(id); i++) id = $"{slug}-{i}";
        return id;
    }

    private static string ExtractText(ContainerInline? inline)
    {
        if (inline is null) return "";
        var sb = new StringBuilder();
        Walk(inline, sb);
        return sb.ToString();
    }

    private static void Walk(Inline inline, StringBuilder sb)
    {
        switch (inline)
        {
            case LiteralInline lit:
                sb.Append(lit.Content.ToString());
                break;
            case CodeInline code:
                sb.Append(code.Content);
                break;
            case HtmlEntityInline entity:
                sb.Append(entity.Transcoded.ToString());
                break;
            case AutolinkInline link:
                sb.Append(link.Url);
                break;
            case LineBreakInline:
                sb.Append(' ');
                break;
            case ContainerInline container:
                foreach (var child in container) Walk(child, sb);
                break;
        }
    }
}
