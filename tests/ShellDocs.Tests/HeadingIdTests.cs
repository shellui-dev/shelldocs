using System.Net;
using System.Text.RegularExpressions;
using Markdig;
using ShellDocs.Core;
using ShellDocs.Markdown;
using Xunit;

namespace ShellDocs.Tests;

// TOC links, search anchors and heading tags used to slug headings three different ways.
public class HeadingIdTests : IDisposable
{
    public class Callout { }

    private static readonly Regex HeadingTag = new(@"<h([23])\b[^>]*\bid=""([^""]*)""", RegexOptions.Compiled);

    private static MarkdownRenderer Renderer() => new(new TypeRegistry().Register<Callout>());

    private static string[] HtmlIds(string html) =>
        HeadingTag.Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups[2].Value)).ToArray();

    private static string[] TocIds(RenderedDocument doc) =>
        doc.Headings.Where(h => h.Level is 2 or 3).Select(h => h.Id).ToArray();

    public static TheoryData<string, string[]> Cases => new()
    {
        { "## Can't evaluate", ["cant-evaluate"] },
        { "## razor:preview fences", ["razorpreview-fences"] },
        { "## Tabs\n\n## Tabs\n\n## Tabs", ["tabs", "tabs-1", "tabs-2"] },
        { "## Tabs\n\n## Tabs 1\n\n## Tabs", ["tabs", "tabs-1", "tabs-2"] },
        { "## v0.4.1\n\n### Upgrading from 0.3", ["v0.4.1", "upgrading-from-0.3"] },
        { "## Prop `Value`", ["prop-value"] },
        { "## Use **`Button`** with _care_", ["use-button-with-care"] },
        { "## See [the button](/docs/button) docs", ["see-the-button-docs"] },
        { "## Tom &amp; Jerry", ["tom-jerry"] },
        { "## Café crème", ["cafe-creme"] },
        { "## 🚀 Launch", ["launch"] },
        { "## Title {#custom-id}", ["title-custom-id"] },
        { "# Page\n\n## Page", ["page-1"] },
        { "## Setup\n\n```razor:preview\n<Callout>\n\n## Hidden\n\n</Callout>\n```\n\n## Setup", ["setup", "setup-1"] },
        { "## Setup\n\n<Callout>\n\n## Inside\n\n</Callout>\n\n### Next", ["setup", "next"] },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void TocIds_MatchTheRenderedHeadingIds(string markdown, string[] expected)
    {
        var doc = Renderer().Render(markdown);

        Assert.Equal(expected, TocIds(doc));
        Assert.Equal(expected, HtmlIds(doc.Html));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void ReadHeadings_MatchesRender(string markdown, string[] expected)
    {
        var renderer = Renderer();
        Assert.Equal(renderer.Render(markdown).Headings, renderer.ReadHeadings(markdown));
        Assert.Equal(expected, renderer.ReadHeadings(markdown).Where(h => h.Level is 2 or 3).Select(h => h.Id));
    }

    [Fact]
    public void Text_ReadsLikeTheHeading()
    {
        var doc = Renderer().Render("## Tom &amp; Jerry\n\n## See [the button](/docs/button) docs");
        Assert.Equal(["Tom & Jerry", "See the button docs"], doc.Headings.Select(h => h.Text));
    }

    [Fact]
    public void PipelineWithoutAutoIdentifiers_StillGivesTheTagsTheTocIds()
    {
        var pipeline = new MarkdownPipelineBuilder().Build();
        var doc = new MarkdownRenderer(new TypeRegistry(), pipeline).Render("## v0.4.1\n\n## Can't stop\n\n## Can't stop");

        Assert.Equal(["v0.4.1", "cant-stop", "cant-stop-1"], TocIds(doc));
        Assert.Equal(TocIds(doc), HtmlIds(doc.Html));
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "shelldocs-heading-ids-" + Guid.NewGuid().ToString("N"));

    private static string Anchor(string url) => url[(url.IndexOf('#') + 1)..];

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private const string Page = "---\ntitle: Notes\n---\n# Notes\n\n## v0.4.1\n\n### Can't evaluate\n\n## Tabs\n\n" +
        "<Callout>\n\n## Inside\n\n</Callout>\n\n## Tabs\n\n## razor:preview fences\n";

    [Fact]
    public void SearchAnchors_MatchTheRenderedHeadingIds()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "notes.md"), Page);
        var renderer = Renderer();

        var index = SearchIndex.FromGraph(NavigationGraphBuilder.Build(_root), renderer.ReadHeadings);

        var anchors = index.Entries.Where(e => e.Kind == SearchEntryKind.Heading).Select(e => Anchor(e.Url)).ToArray();
        Assert.Equal(HtmlIds(renderer.Render(Page).Html), anchors);
        Assert.Equal(["v0.4.1", "cant-evaluate", "tabs", "tabs-1", "razorpreview-fences"], anchors);
    }

    [Fact]
    public void SearchAnchors_WithoutARenderer_UseMarkdigIds()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "notes.md"), "---\ntitle: Notes\n---\n## v0.4.1\n\n### Can't evaluate\n\n## Tabs\n\n## Tabs\n");

        var index = SearchIndex.FromGraph(NavigationGraphBuilder.Build(_root));

        var headings = index.Entries.Where(e => e.Kind == SearchEntryKind.Heading).ToList();
        Assert.Equal(["v0.4.1", "cant-evaluate", "tabs", "tabs-1"], headings.Select(e => Anchor(e.Url)));
        Assert.Equal("Can't evaluate", headings[1].Title);
    }
}
