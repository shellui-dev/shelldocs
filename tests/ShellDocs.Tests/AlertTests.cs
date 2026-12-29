using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using ShellDocs.Components.Content;
using ShellDocs.Core;
using ShellDocs.Markdown;
using Xunit;

namespace ShellDocs.Tests;

// GitHub alerts (`> [!NOTE]`) render with <Callout>'s markup.
public class AlertTests
{
    public class Button { }

    private static string Html(string markdown) => new MarkdownRenderer().Render(markdown).Html;

    [Theory]
    [InlineData("NOTE", "info", "Note")]
    [InlineData("TIP", "tip", "Tip")]
    [InlineData("IMPORTANT", "info", "Important")]
    [InlineData("WARNING", "warning", "Warning")]
    [InlineData("CAUTION", "danger", "Caution")]
    public void EachKind_RendersAsItsCalloutVariant(string marker, string variant, string title)
    {
        var html = Html($"> [!{marker}]\n> Body text.");

        Assert.Contains($"<div class=\"callout callout-{variant}\" data-shelldocs-alert=\"{marker.ToLowerInvariant()}\" shelldocs-callout>", html);
        Assert.Contains($"<div class=\"callout-title\" shelldocs-callout>{title}</div>", html);
        Assert.Contains("<p>Body text.</p>", html);
        Assert.DoesNotContain("<blockquote", html);
        Assert.DoesNotContain("[!", html);
    }

    [Theory]
    [InlineData("note")]
    [InlineData("Note")]
    [InlineData("wArNiNg")]
    public void Marker_IsCaseInsensitive(string marker)
    {
        Assert.Contains("class=\"callout callout-", Html($"> [!{marker}]\n> Body."));
    }

    [Fact]
    public void TrailingSpaces_AfterTheMarker_AreAllowed()
    {
        Assert.Contains("callout-tip", Html("> [!TIP]   \n> Body."));
    }

    [Fact]
    public void BlankQuoteLine_AfterTheMarker_StillAnAlert_WithoutAnEmptyParagraph()
    {
        var html = Html("> [!NOTE]\n>\n> Second paragraph.");

        Assert.Contains("callout-info", html);
        Assert.Contains("<p>Second paragraph.</p>", html);
        Assert.DoesNotContain("<p></p>", html);
    }

    [Theory]
    [InlineData("> Just a quote.")]
    [InlineData("> [!FOO]\n> Unknown marker.")]
    [InlineData("> First line.\n> [!NOTE]\n> Marker not on the first line.")]
    [InlineData("> [!NOTE] Text on the marker's line.")]
    [InlineData("> [!NOTE]")]
    [InlineData("> [NOTE]\n> No bang.")]
    public void OtherBlockquotes_AreUntouched(string markdown)
    {
        var html = Html(markdown);

        Assert.Contains("<blockquote>", html);
        Assert.DoesNotContain("callout", html);
    }

    [Fact]
    public void NestedMarkdown_StillRenders()
    {
        var html = Html("> [!WARNING]\n> Read **this** and [the guide](/docs/guide), run `dotnet build`:\n>\n> - one\n> - two\n>\n> ```bash\n> shelldocs build\n> ```");

        Assert.Contains("<strong>this</strong>", html);
        Assert.Contains("<a href=\"/docs/guide\">the guide</a>", html);
        Assert.Contains("<code>dotnet build</code>", html);
        Assert.Matches("<ul>\\s*<li>one</li>\\s*<li>two</li>\\s*</ul>", html);
        Assert.Contains("shelldocs-codeblock", html);
        // Everything sits inside the callout's content box.
        var content = html.IndexOf("callout-content", StringComparison.Ordinal);
        Assert.True(content > 0 && content < html.IndexOf("<strong>", StringComparison.Ordinal));
    }

    [Fact]
    public void InlineComponents_InsideAnAlert_BecomeSlots()
    {
        var doc = new MarkdownRenderer(new TypeRegistry().Register<Button>()).Render("> [!TIP]\n> Click <Button Variant=\"Default\" /> now.");

        Assert.IsType<ComponentSlot>(Assert.Single(doc.Slots));
        var content = doc.Html.IndexOf("callout-content", StringComparison.Ordinal);
        Assert.True(content > 0 && content < doc.Html.IndexOf("data-shelldocs-slot=\"component\"", StringComparison.Ordinal));
    }

    [Fact]
    public void QuoteInsideAList_IsNotAnAlert_AsOnGitHub()
    {
        Assert.DoesNotContain("callout", Html("- > [!NOTE]\n  > In a list."));
    }

    [Fact]
    public void SearchBody_KeepsTheText_DropsTheMarker()
    {
        var text = MarkdownPlainText.Extract("Intro.\n\n> [!note]\r\n> Remember the **flag**.\n\n> [!FOO]\n> Kept.");

        Assert.Contains("Remember the flag.", text);
        Assert.DoesNotContain("[!note]", text);
        Assert.Contains("[!FOO]", text);
    }

    [Fact]
    public void LlmsMarkdown_KeepsTheAlertAsWritten()
    {
        var root = Path.Combine(Path.GetTempPath(), "shelldocs-alert-llms-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "docs"));
        File.WriteAllText(Path.Combine(root, "docs", "page.md"), "---\ntitle: Page\n---\n# Page\n\n> [!WARNING]\n> Back up first.\n");
        try
        {
            var files = new ComponentRenderHarness(o => { o.ContentRoot = root; o.EnableLlmsTxt(); })
                .Services.GetRequiredService<ShellDocs.Components.Llms.LlmsTxtFiles>();
            Assert.Contains("> [!WARNING]\n> Back up first.", files.Get("/docs/page.md", "https://example.com")!.Body);
        }
        finally { try { Directory.Delete(root, recursive: true); } catch { } }
    }

    [Theory]
    [InlineData("NOTE", "info", "Note")]
    [InlineData("TIP", "tip", "Tip")]
    [InlineData("WARNING", "warning", "Warning")]
    [InlineData("CAUTION", "danger", "Caution")]
    public async Task Markup_MatchesTheCalloutComponent(string marker, string variant, string title)
    {
        var harness = new ComponentRenderHarness(o => o.ContentRoot = Path.Combine(Path.GetTempPath(), "shelldocs-no-content-" + Guid.NewGuid().ToString("N")));
        var component = await harness.RenderAsync<Callout>(new() { ["Variant"] = variant, ["Title"] = title, ["Text"] = "Body." });
        var alert = await harness.RenderAsync<MarkdownContent>(new() { ["Markdown"] = $"> [!{marker}]\n> Body." });

        static string Shell(string html)
        {
            html = Regex.Replace(html, ">\\s+<", "><");
            html = Regex.Replace(html, " data-shelldocs-alert=\"[a-z]+\"", "");
            var start = html.IndexOf("<div class=\"callout ", StringComparison.Ordinal);
            var end = html.IndexOf("<div class=\"callout-content\"", start, StringComparison.Ordinal);
            return html[start..end];
        }

        Assert.Equal(Shell(component), Shell(alert));
    }
}
