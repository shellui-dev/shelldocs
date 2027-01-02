using Markdig.Syntax;
using ShellDocs.Core;

namespace ShellDocs.Markdown;

// TOC headings, with the ids Markdig's auto-identifier pass gave the heading tags.
internal static class HeadingExtractor
{
    public static IReadOnlyList<Heading> Extract(MarkdownDocument document) => MarkdownHeadings.Read(document);
}
