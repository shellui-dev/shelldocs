using System.Text.RegularExpressions;
using ShellDocs.Components;
using ShellDocs.Components.Chrome;
using ShellDocs.Components.Layouts;
using ShellDocs.Markdown;
using Xunit;

namespace ShellDocs.Tests;

// The chrome's accessibility contract as prerendered HTML, CSS and shelldocs.js ship it.
public class AccessibilityTests : IDisposable
{
    private readonly string _root;

    public AccessibilityTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "shelldocs-a11y-" + Guid.NewGuid().ToString("N"));
        Write("docs/introduction.md", "Introduction", "## Overview\n\nText.\n\n## Usage\n\nText.");
        Write("docs/installation.md", "Installation");
        Write("docs/components/index.md", "Components");
        Write("docs/components/button.md", "Button");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private void Write(string rel, string title, string body = "")
    {
        var full = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, $"---\ntitle: {title}\n---\n# {title}\n\n{body}\n");
    }

    private ComponentRenderHarness Harness(string path = "/docs/introduction", DocsLayoutVariant layout = DocsLayoutVariant.Sidebar) => new(o =>
    {
        o.ContentRoot = _root;
        o.LayoutVariant = layout;
        o.GitHubRepo = "example/repo";
        o.AddNavLink("Docs", "/docs/introduction");
    }, "http://localhost" + path);

    // The first <a>, <button> or <input> in the markup.
    private static string FirstFocusable(string html) => Regex.Match(html, "<(a|button|input)\\b[^>]*>").Value;

    [Theory]
    [InlineData(DocsLayoutVariant.Sidebar)]
    [InlineData(DocsLayoutVariant.TopNav)]
    public async Task DocsLayout_StartsWithASkipLink_ToOneFocusableMain(DocsLayoutVariant variant)
    {
        var html = await Harness(layout: variant).RenderAsync<DocsLayout>();

        Assert.StartsWith("<a class=\"shelldocs-skip-link\" href=\"#main-content\"", FirstFocusable(html));
        Assert.Contains(">Skip to content</a>", html);
        Assert.Single(Regex.Matches(html, "<main\\b"));
        Assert.Matches("<main class=\"docs-main\" id=\"main-content\" tabindex=\"-1\"", html);
    }

    [Fact]
    public async Task HomeLayout_StartsWithASkipLink_ToOneFocusableMain()
    {
        var html = await Harness("/").RenderAsync<HomeLayout>();

        Assert.StartsWith("<a class=\"shelldocs-skip-link\" href=\"#main-content\"", FirstFocusable(html));
        Assert.Single(Regex.Matches(html, "<main\\b"));
        Assert.Matches("<main class=\"home-main\" id=\"main-content\" tabindex=\"-1\"", html);
    }

    [Fact]
    public async Task DocsLayout_Landmarks_HaveDistinctNames()
    {
        var html = await Harness().RenderAsync<DocsLayout>();

        var labels = Regex.Matches(html, "<(nav|aside)\\b[^>]*aria-label=\"([^\"]+)\"").Select(m => m.Groups[2].Value).ToList();
        Assert.Contains("Sidebar", labels);
        Assert.Contains("Docs", labels);
        Assert.Equal(labels.Count, labels.Distinct().Count());
        // The drawer that toggles control.
        Assert.Matches("<aside class=\"docs-sidebar-slot\" id=\"docs-sidebar\"", html);
        Assert.Matches("data-mobile-nav-toggle aria-expanded=\"false\" aria-controls=\"docs-sidebar\"", html);
        Assert.DoesNotContain("role=\"toolbar\"", html);
    }

    [Fact]
    public async Task Sidebar_MarksOnlyTheCurrentPage()
    {
        var html = await Harness().RenderAsync<DocsSidebar>();

        Assert.Contains("<a class=\"sidebar-item active\" href=\"/docs/introduction\" aria-current=\"page\">", html);
        Assert.Matches("<a class=\"sidebar-item \" href=\"/docs/installation\">", html);
        Assert.Single(Regex.Matches(html, "aria-current=\"page\""));

        var section = await Harness("/docs/components").RenderAsync<DocsSidebar>();
        Assert.Matches("class=\"[^\"]*sidebar-section-link active\" href=\"/docs/components\" aria-current=\"page\"", section);
        Assert.Single(Regex.Matches(section, "aria-current=\"page\""));
    }

    [Fact]
    public async Task SearchDialog_IsAModalDialog_WithAComboboxAndStatus()
    {
        var html = await Harness().RenderAsync<SearchDialog>();

        var dialog = Regex.Match(html, "<div class=\"search-backdrop\"[^>]*>").Value;
        Assert.Contains("role=\"dialog\"", dialog);
        Assert.Contains("aria-modal=\"true\"", dialog);
        Assert.Contains("aria-label=\"Search docs\"", dialog);

        var input = Regex.Match(html, "<input[^>]*data-search-input[^>]*>").Value;
        Assert.Contains("role=\"combobox\"", input);
        Assert.Contains("aria-autocomplete=\"list\"", input);
        Assert.Contains("aria-expanded=\"false\"", input);
        Assert.Matches("data-search-status role=\"status\" aria-live=\"polite\"", html);
    }

    [Fact]
    public async Task Selectors_AreDisclosuresOfLinks_NotListboxes()
    {
        var html = await new ComponentRenderHarness(o =>
        {
            o.ContentRoot = _root;
            o.AddPackage("core", "Core", "The core", "/docs/introduction");
            o.AddPackage("ui", "UI", "Components", "/docs/components");
        }, "http://localhost/docs/introduction").RenderAsync<PackageSelector>();

        Assert.DoesNotContain("listbox", html);
        Assert.DoesNotContain("role=\"option\"", html);
        Assert.Matches("<button type=\"button\" class=\"pkg-trigger\" aria-expanded=\"false\" aria-label=\"Package: Core\"", html);
        Assert.Matches("class=\"pkg-option selected\" aria-current=\"true\"", html);
        Assert.Single(Regex.Matches(html, "aria-current="));
    }

    [Fact]
    public async Task IconOnlyControls_HaveNames_AndHandWrittenSvgsAreHidden()
    {
        var html = await Harness(layout: DocsLayoutVariant.TopNav).RenderAsync<DocsLayout>();

        foreach (var label in new[] { "Toggle navigation", "Toggle theme", "GitHub", "Search" })
            Assert.Contains($"aria-label=\"{label}\"", html);
        // Every <svg> is decorative: ShellIcons render aria-hidden, the inline ones say so too.
        Assert.All(Regex.Matches(html, "<svg\\b[^>]*>"), m => Assert.Contains("aria-hidden=\"true\"", m.Value));

        var code = new MarkdownRenderer().Render("```cs\nvar x = 1;\n```").Html;
        Assert.Contains("aria-label=\"Copy code\"", code);
        Assert.All(Regex.Matches(code, "<svg\\b[^>]*>"), m => Assert.Contains("aria-hidden=\"true\" focusable=\"false\"", m.Value));
    }

    [Fact]
    public void ThemeCss_ReducedMotion_StopsTransitionsAnimationsAndSmoothScroll()
    {
        var css = File.ReadAllText(Asset("shelldocs-theme.css"));
        var block = Regex.Match(css, @"@media \(prefers-reduced-motion: reduce\) \{(?<body>.*?)\n\}", RegexOptions.Singleline);
        Assert.True(block.Success);
        var body = block.Groups["body"].Value;
        Assert.Matches(@"\*,\s*\*::before,\s*\*::after \{", body);
        Assert.Contains("animation-duration: 0.01ms !important", body);
        Assert.Contains("transition-duration: 0.01ms !important", body);
        Assert.Contains("transition-delay: 0s !important", body);
        Assert.Contains("scroll-behavior: auto !important", body);
        Assert.Contains("::view-transition-new(root)", body);
    }

    [Fact]
    public void ThemeCss_HasSkipLink_SrOnly_AndAFocusRingOnTheRingToken()
    {
        var css = File.ReadAllText(Asset("shelldocs-theme.css"));
        Assert.Matches(@"\.shelldocs-skip-link \{[^}]*position: fixed;[^}]*transform: translateY\(", css);
        Assert.Matches(@"\.shelldocs-skip-link:focus \{ transform: none; \}", css);
        Assert.Matches(@"\.shelldocs-sr-only \{[^}]*clip-path: inset\(50%\);", css);
        Assert.Matches(@"@layer base \{\s*:where\(\.docs-shell, \.home-shell, \.search-backdrop\)[^{]*:focus-visible \{\s*outline: 2px solid var\(--ring\);", css);
    }

    [Fact]
    public void ShelldocsJs_ScrollsInstantly_UnderReducedMotion()
    {
        var js = File.ReadAllText(Asset("shelldocs.js"));
        Assert.Contains("prefers-reduced-motion: reduce", js);
        Assert.DoesNotContain("behavior: 'smooth'", js);
        Assert.Contains("behavior: window.shelldocsA11y.scrollBehavior()", js);
    }

    [Fact]
    public void ShelldocsJs_KeepsAriaStateInStep()
    {
        var js = File.ReadAllText(Asset("shelldocs.js"));
        // TOC scroll-spy, the drawer as a modal dialog, copy announcements, the search combobox.
        Assert.Contains("next.setAttribute('aria-current', 'true')", js);
        Assert.Contains("drawer.setAttribute('role', 'dialog')", js);
        Assert.Contains("drawer.setAttribute('aria-modal', 'true')", js);
        Assert.Contains("closeMobileNav(true)", js);
        Assert.Contains("window.shelldocsA11y.announce('Copied to clipboard')", js);
        Assert.Contains("aria-controls', 'shelldocs-search-results'", js);
        Assert.Contains("button.setAttribute('aria-expanded', inside ? 'true' : 'false')", js);
        // The skip link's target takes focus after the same-page scroll.
        Assert.Contains("target.focus({ preventScroll: true })", js);
    }

    private static string Asset(string name)
    {
        var testDir = Path.GetDirectoryName(typeof(AccessibilityTests).Assembly.Location)!;
        foreach (var candidate in new[]
        {
            Path.Combine(testDir, "wwwroot", "_content", "ShellDocs.Components", name),
            Path.Combine(testDir, "..", "..", "..", "..", "..", "src", "ShellDocs.Components", "wwwroot", name)
        })
        {
            var full = Path.GetFullPath(candidate);
            if (File.Exists(full)) return full;
        }
        throw new FileNotFoundException(name);
    }
}
