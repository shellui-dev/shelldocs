using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using ShellDocs.Components;
using ShellDocs.Components.Chrome;
using ShellDocs.Components.Content;
using ShellDocs.Components.Llms;
using ShellDocs.Core;
using Xunit;

namespace ShellDocs.Tests;

// content/docs: introduction, guide (draft), wip/ (only drafts), then setup.
public class DraftTests : IDisposable
{
    private const string Site = "https://example.com";
    private readonly string _root;

    public DraftTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "shelldocs-drafts-" + Guid.NewGuid().ToString("N"));
        Write("docs/introduction.md", "---\ntitle: Introduction\norder: 1\n---\n# Introduction\n");
        Write("docs/guide.md", "---\ntitle: Guide\norder: 2\ndraft: true\n---\n# Guide\n\nUnfinished zebra text.\n");
        Write("docs/setup.md", "---\ntitle: Setup\norder: 3\ndraft: false\n---\n# Setup\n");
        Write("docs/wip/idea.md", "---\ntitle: Idea\ndraft: true\n---\n# Idea\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private void Write(string rel, string content)
    {
        var full = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private ComponentRenderHarness Harness(bool? showDrafts, string uri = "http://localhost/docs/introduction") => new(o =>
    {
        o.ContentRoot = _root;
        o.ShowDrafts = showDrafts;
        o.EnableLlmsTxt();
    }, uri);

    private static IEnumerable<string> Urls(NavigationGraph graph)
        => graph.Flatten().Where(n => n.Kind == NodeKind.Page).Select(n => n.Url);

    [Fact]
    public void Builder_LeavesDraftsOut_ByDefault()
    {
        var graph = NavigationGraphBuilder.Build(_root);

        Assert.Null(graph.ResolveByUrl("/docs/guide"));
        Assert.Null(graph.ResolveByUrl("/docs/wip/idea"));
        Assert.DoesNotContain("/docs/guide", graph.AllUrls); // what `shelldocs build` prerenders and puts in sitemap.xml
        Assert.Equal(["/docs/introduction", "/docs/setup"], Urls(graph));
        // A folder holding only drafts goes with them.
        Assert.DoesNotContain(graph.Flatten(), n => n.Kind == NodeKind.Section && n.Title == "Wip");

        var setup = graph.ResolveByUrl("/docs/setup")!;
        Assert.Equal("/docs/introduction", graph.GetPrevNext(setup).Prev?.Url);
    }

    [Fact]
    public void Builder_IncludeDrafts_FlagsThem()
    {
        var graph = NavigationGraphBuilder.Build(_root, includeDrafts: true);

        Assert.True(graph.ResolveByUrl("/docs/guide")!.IsDraft);
        Assert.True(graph.ResolveByUrl("/docs/wip/idea")!.IsDraft);
        Assert.False(graph.ResolveByUrl("/docs/setup")!.IsDraft);
        var guide = graph.ResolveByUrl("/docs/guide")!;
        Assert.Equal("/docs/introduction", graph.GetPrevNext(guide).Prev?.Url);
    }

    [Fact]
    public void EmptyFolder_WithoutDrafts_KeepsItsSection()
    {
        Directory.CreateDirectory(Path.Combine(_root, "docs", "later"));
        Assert.Contains(NavigationGraphBuilder.Build(_root).Flatten(), n => n.Kind == NodeKind.Section && n.Title == "Later");
    }

    [Fact]
    public void Hidden_LeavesThemOutOfSearchAndLlms()
    {
        var sp = Harness(showDrafts: false).Services;

        Assert.Null(sp.GetRequiredService<NavigationGraph>().ResolveByUrl("/docs/guide"));
        Assert.DoesNotContain(sp.GetRequiredService<SearchIndex>().Entries, e => e.Url.StartsWith("/docs/guide", StringComparison.Ordinal));
        var llms = sp.GetRequiredService<LlmsTxtFiles>();
        Assert.Null(llms.Get("/docs/guide.md", Site));
        Assert.DoesNotContain("guide", llms.Get("/llms.txt", Site)!.Body);
        Assert.DoesNotContain("zebra", llms.Get("/llms-full.txt", Site)!.Body);
    }

    [Fact]
    public void Shown_IncludesThemEverywhere()
    {
        var sp = Harness(showDrafts: true).Services;

        Assert.True(sp.GetRequiredService<NavigationGraph>().ResolveByUrl("/docs/guide")!.IsDraft);
        Assert.Contains(sp.GetRequiredService<SearchIndex>().Entries, e => e.Url == "/docs/guide" && e.Body!.Contains("zebra"));
        var llms = sp.GetRequiredService<LlmsTxtFiles>();
        Assert.NotNull(llms.Get("/docs/guide.md", Site));
        Assert.Contains("/docs/guide.md", llms.Get("/llms.txt", Site)!.Body);
    }

    [Fact]
    public async Task Sidebar_MarksDrafts_WhenShown()
    {
        var shown = await Harness(showDrafts: true).RenderAsync<DocsSidebar>();
        var hidden = await Harness(showDrafts: false).RenderAsync<DocsSidebar>();

        Assert.Matches("<a class=\"sidebar-item \" href=\"/docs/guide\" data-draft=\"true\"[^>]*>.*?<span class=\"sidebar-draft-badge\"[^>]*>Draft</span>", shown);
        Assert.DoesNotMatch("href=\"/docs/setup\" data-draft", shown);
        Assert.DoesNotContain("/docs/guide", hidden);
        Assert.DoesNotContain("sidebar-draft-badge", hidden);
    }

    [Fact]
    public async Task Page_ShowsADraftBadge()
    {
        var harness = Harness(showDrafts: true);
        var draft = await harness.RenderAsync<MarkdownContent>(new() { ["Markdown"] = File.ReadAllText(Path.Combine(_root, "docs", "guide.md")) });
        var published = await harness.RenderAsync<MarkdownContent>(new() { ["Markdown"] = File.ReadAllText(Path.Combine(_root, "docs", "setup.md")) });

        Assert.Matches("<span class=\"docs-draft-badge\"[^>]*>Draft</span>", draft);
        Assert.DoesNotContain("docs-draft-badge", published);
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    [InlineData("Staging", false)]
    public void Default_ShowsDrafts_OnlyInDevelopment(string environment, bool shown)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new Env(environment));
        services.AddShellDocs(o => o.ContentRoot = _root);
        var graph = services.BuildServiceProvider().GetRequiredService<NavigationGraph>();

        Assert.Equal(shown, graph.ResolveByUrl("/docs/guide") is not null);
    }

    [Fact]
    public void ShowDrafts_OverridesTheEnvironment()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new Env("Development"));
        services.AddShellDocs(o => { o.ContentRoot = _root; o.ShowDrafts = false; });

        Assert.Null(services.BuildServiceProvider().GetRequiredService<NavigationGraph>().ResolveByUrl("/docs/guide"));
    }

    [Theory]
    [InlineData(true, "Development")]
    [InlineData(null, "Development")]
    [InlineData(true, "Production")]
    public void Export_HidesDraftsWhateverShowDraftsSays(bool? showDrafts, string environment)
    {
        var options = new ShellDocsOptions { ShowDrafts = showDrafts };

        Assert.False(options.DraftsShown(new Env(environment), exporting: true));
        Assert.Equal(showDrafts ?? environment == "Development", options.DraftsShown(new Env(environment), exporting: false));
    }

    [Fact]
    public void NoHostEnvironment_HidesDrafts()
    {
        var services = new ServiceCollection();
        services.AddShellDocs(o => o.ContentRoot = _root);

        Assert.Null(services.BuildServiceProvider().GetRequiredService<NavigationGraph>().ResolveByUrl("/docs/guide"));
    }

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
