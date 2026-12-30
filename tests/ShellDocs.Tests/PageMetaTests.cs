using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using ShellDocs.Components;
using ShellDocs.Components.Chrome;
using ShellDocs.Components.Content;
using ShellDocs.Core;
using Xunit;

namespace ShellDocs.Tests;

public class PageMetaTests : IDisposable
{
    private const string Template = "https://github.com/acme/site/edit/main/docs/content/{path}";
    private readonly string _root;

    public PageMetaTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "shelldocs-meta-" + Guid.NewGuid().ToString("N"));
        Write("intro.md", "title: Intro");
        Write("docs/components/button.md", "title: Button");
        Write("docs/v0.2.1/getting-started.md", "title: Old start");
        Write("docs/v0.3/getting-started.md", "title: New start");
        Write("docs/custom.md", "title: Custom\neditUrl: https://example.com/elsewhere/{path}");
        Write("docs/no-edit.md", "title: No edit\neditUrl: false");
        Write("docs/dated.md", "title: Dated\nlastUpdated: 2026-12-01");
        Write("docs/bad-date.md", "title: Bad date\nlastUpdated: 12/01/2026");
        Write("docs/no-date.md", "title: No date\nlastUpdated: false");
        Write("docs/my guide.md", "title: Spaced");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private void Write(string rel, string frontmatter)
    {
        var full = Path.Combine(_root, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, $"---\n{frontmatter}\n---\nBody.\n");
    }

    private NavigationNode Node(string url)
        => NavigationGraphBuilder.Build(_root).ResolveByUrl(url) ?? throw new InvalidOperationException(url);

    private string? Edit(string url, string? template = Template) => PageMetadata.EditUrl(template, _root, Node(url));

    // --- {path} ---

    [Fact]
    public void EditUrl_RootPage()
        => Assert.Equal("https://github.com/acme/site/edit/main/docs/content/intro.md", Edit("/intro"));

    [Fact]
    public void EditUrl_NestedFolder()
        => Assert.Equal("https://github.com/acme/site/edit/main/docs/content/docs/components/button.md", Edit("/docs/components/button"));

    [Fact]
    public void EditUrl_VersionFolders_KeepTheirOwnFile()
    {
        Assert.Equal("https://github.com/acme/site/edit/main/docs/content/docs/v0.2.1/getting-started.md", Edit("/docs/v0.2.1/getting-started"));
        Assert.Equal("https://github.com/acme/site/edit/main/docs/content/docs/v0.3/getting-started.md", Edit("/docs/v0.3/getting-started"));
    }

    [Fact]
    public void SourcePath_UsesForwardSlashes_WhateverTheSeparator()
    {
        var file = Path.Combine(_root, "docs", "components", "button.md");
        Assert.Equal("docs/components/button.md", PageMetadata.SourcePath(_root, file));
        Assert.Equal("docs/components/button.md", PageMetadata.SourcePath(_root + Path.DirectorySeparatorChar, file));
    }

    [Fact]
    public void SourcePath_OutsideTheContentRoot_IsNull()
        => Assert.Null(PageMetadata.SourcePath(Path.Combine(_root, "docs"), Path.Combine(_root, "intro.md")));

    [Fact]
    public void EditUrl_EscapesEachSegment()
        => Assert.Equal("https://github.com/acme/site/edit/main/docs/content/docs/my%20guide.md", Edit("/docs/my guide"));

    [Fact]
    public void FormatEditUrl_TemplateWithoutToken_IsUsedAsIs()
        => Assert.Equal("https://example.com/edit", PageMetadata.FormatEditUrl("https://example.com/edit", "a/b.md"));

    // --- frontmatter ---

    [Fact]
    public void EditUrl_FrontmatterOverride_WinsAndTakesPath()
        => Assert.Equal("https://example.com/elsewhere/docs/custom.md", Edit("/docs/custom"));

    [Fact]
    public void EditUrl_FrontmatterOverride_WorksWithoutTemplate()
        => Assert.Equal("https://example.com/elsewhere/docs/custom.md", Edit("/docs/custom", template: null));

    [Fact]
    public void EditUrl_FrontmatterFalse_Hides()
        => Assert.Null(Edit("/docs/no-edit"));

    [Fact]
    public void EditUrl_NoTemplate_NoLink()
        => Assert.Null(Edit("/intro", template: null));

    [Fact]
    public void LastUpdated_FromFrontmatter()
    {
        var date = PageMetadata.LastUpdated(Node("/docs/dated"), _root, gitDates: null);
        Assert.Equal(new DateTime(2026, 12, 1), date?.Date);
    }

    [Fact]
    public void LastUpdated_InvalidOrAmbiguousDate_IsIgnored()
    {
        Assert.Null(PageMetadata.LastUpdated(Node("/docs/bad-date"), _root, gitDates: null));
        Assert.Null(PageMetadata.ParseDate("not a date"));
        Assert.Null(PageMetadata.ParseDate("2026-13-01"));
        Assert.NotNull(PageMetadata.ParseDate("2026-12-01T10:30:00+02:00"));
        Assert.NotNull(PageMetadata.ParseDate("2026-12-01T10:30:00Z"));
    }

    [Fact]
    public void LastUpdated_FrontmatterWinsOverGit_GitFillsTheRest()
    {
        var git = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase)
        {
            ["docs/dated.md"] = new DateTimeOffset(2025, 1, 2, 0, 0, 0, TimeSpan.Zero),
            ["docs/components/button.md"] = new DateTimeOffset(2025, 3, 4, 0, 0, 0, TimeSpan.Zero),
            ["docs/no-date.md"] = new DateTimeOffset(2025, 3, 4, 0, 0, 0, TimeSpan.Zero),
            ["docs/bad-date.md"] = new DateTimeOffset(2025, 5, 6, 0, 0, 0, TimeSpan.Zero),
        };
        Assert.Equal(new DateTime(2026, 12, 1), PageMetadata.LastUpdated(Node("/docs/dated"), _root, git)?.Date);
        Assert.Equal(new DateTime(2025, 3, 4), PageMetadata.LastUpdated(Node("/docs/components/button"), _root, git)?.Date);
        Assert.Equal(new DateTime(2025, 5, 6), PageMetadata.LastUpdated(Node("/docs/bad-date"), _root, git)?.Date);
        Assert.Null(PageMetadata.LastUpdated(Node("/docs/no-date"), _root, git));
        Assert.Null(PageMetadata.LastUpdated(Node("/intro"), _root, git));
    }

    [Fact]
    public void FormatDate_IsInvariant()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
            var date = new DateTimeOffset(2026, 12, 1, 23, 0, 0, TimeSpan.FromHours(-5));
            Assert.Equal("1 December 2026", PageMetadata.FormatDate(date));
            Assert.Equal("2026-12-01", PageMetadata.DateTimeAttribute(date));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    }

    // --- git ---

    [Fact]
    public void GitLog_Parse_FirstDatePerFileIsItsLatest()
    {
        var output =
            "\u001e2026-11-20T09:15:00+01:00\n\ndocs/intro.md\ndocs/components/button.md\n" +
            "\u001e2026-10-01T12:00:00Z\r\n\r\ndocs/intro.md\r\ndocs/old.md\r\n" +
            "\u001enot-a-date\n\ndocs/ignored.md\n";

        var dates = GitLastUpdated.Parse(output);

        Assert.Equal(DateTimeOffset.Parse("2026-11-20T09:15:00+01:00"), dates["docs/intro.md"]);
        Assert.Equal(DateTimeOffset.Parse("2026-11-20T09:15:00+01:00"), dates["docs/components/button.md"]);
        Assert.Equal(DateTimeOffset.Parse("2026-10-01T12:00:00Z"), dates["docs/old.md"]);
        Assert.False(dates.ContainsKey("docs/ignored.md"));
        Assert.Equal(3, dates.Count);
    }

    [Fact]
    public void GitLog_Parse_Empty()
        => Assert.Empty(GitLastUpdated.Parse(""));

    [Fact]
    public async Task Git_Missing_GivesNoDates()
    {
        var dates = await new GitLastUpdated(_root, git: "shelldocs-no-such-git-" + Guid.NewGuid().ToString("N")).LoadAsync();
        Assert.Empty(dates);
    }

    [Fact]
    public async Task Git_NotARepository_GivesNoDates()
    {
        // Whether or not git is installed, a temp folder has no history.
        var dates = await new GitLastUpdated(_root).LoadAsync();
        Assert.Empty(dates);
    }

    [Fact]
    public async Task Git_LoadAsync_RunsOnce()
    {
        var git = new GitLastUpdated(_root, git: "shelldocs-no-such-git");
        Assert.Same(git.LoadAsync(), git.LoadAsync());
        await git.LoadAsync();
    }

    // --- rendered markup ---

    // MarkdownContent feeds DocsPageState, then DocsPageMeta renders, as in DocsLayout.
    public class PageWithMeta : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<MarkdownContent>(0);
            builder.AddAttribute(1, nameof(MarkdownContent.Markdown), "Body.");
            builder.CloseComponent();
            builder.OpenComponent<DocsPageMeta>(2);
            builder.CloseComponent();
        }
    }

    private Task<string> Render(string path, Action<ShellDocsOptions>? configure = null) => new ComponentRenderHarness(o =>
    {
        o.ContentRoot = _root;
        o.EditUrl = Template;
        configure?.Invoke(o);
    }, "http://localhost" + path).RenderAsync<PageWithMeta>();

    [Fact]
    public async Task Renders_EditLink_AndDate()
    {
        var html = await Render("/docs/dated");

        Assert.Matches("<a class=\"docs-page-edit\"[^>]*href=\"https://github.com/acme/site/edit/main/docs/content/docs/dated.md\"", html);
        Assert.Contains("target=\"_blank\" rel=\"noopener\"", html);
        Assert.Contains("Edit this page", html);
        Assert.Matches("Last updated <time datetime=\"2026-12-01\"[^>]*>1 December 2026</time>", html);
        Assert.DoesNotContain("blazor:onclick", html);
    }

    [Fact]
    public async Task EditLinkOnly_WithoutADate()
    {
        var html = await Render("/docs/components/button");
        Assert.Contains("docs-page-edit", html);
        Assert.DoesNotContain("docs-page-updated", html);
    }

    [Fact]
    public async Task Nothing_WhenHiddenAndUndated()
    {
        var html = await Render("/docs/no-edit");
        Assert.DoesNotContain("docs-page-meta", html);
    }

    [Fact]
    public async Task Nothing_OnPagesOutsideTheGraph()
    {
        var html = await Render("/docs/does-not-exist");
        Assert.DoesNotContain("docs-page-meta", html);
    }

    [Fact]
    public async Task Nothing_WithoutOptionsOrFrontmatter()
    {
        var html = await Render("/intro", o => o.EditUrl = null);
        Assert.DoesNotContain("docs-page-meta", html);
    }

    [Fact]
    public async Task GitOn_WithoutARepository_StillRenders()
    {
        var html = await Render("/docs/dated", o => o.LastUpdatedFromGit = true);
        Assert.Contains("1 December 2026", html);
        var undated = await Render("/docs/components/button", o => o.LastUpdatedFromGit = true);
        Assert.DoesNotContain("docs-page-updated", undated);
    }
}
