using System.Collections;
using System.Reflection;
using Xunit;

namespace ShellDocs.Tests;

public class LinkCheckerTests : IDisposable
{
    private readonly string _root;
    private static readonly Type Checker = (AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "shelldocs")
            ?? Assembly.Load("shelldocs"))
        .GetType("ShellDocs.CLI.Commands.LinkChecker", throwOnError: true)!;

    public LinkCheckerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "shelldocs-links-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private void Write(string relative, string content)
    {
        var full = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    // A prerendered page: <base href> as the app writes it, body as given.
    private void Page(string relative, string body, string baseHref = "/") =>
        Write(relative, $"""<!DOCTYPE html><html><head><base href="{baseHref}" /></head><body>{body}</body></html>""");

    private (int Pages, int Links, List<(string Page, string Href, string Reason)> Broken) Check(string? baseHref = null)
    {
        var report = Checker.GetMethod("Check", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
            .Invoke(null, [_root, baseHref])!;
        string Prop(object o, string name) => (string)o.GetType().GetProperty(name)!.GetValue(o)!;
        var broken = ((IEnumerable)report.GetType().GetProperty("Broken")!.GetValue(report)!)
            .Cast<object>()
            .Select(b => (Prop(b, "Page"), Prop(b, "Href"), Prop(b, "Reason")))
            .ToList();
        var type = report.GetType();
        return ((int)type.GetProperty("Pages")!.GetValue(report)!, (int)type.GetProperty("Links")!.GetValue(report)!, broken);
    }

    [Fact]
    public void GoodLinks_AreNotReported()
    {
        Page("index.html", """<a href="/docs/intro">intro</a> <a href="docs/guide#setup">guide</a> <a href="/about">about</a>""");
        Page("docs/intro/index.html", """<h2 id="top-level">x</h2><a href="#top-level">self</a> <a href="/">home</a>""");
        Page("docs/guide/index.html", """<h2 id="setup">Setup</h2>""");
        Write("about.html", "<p>about</p>");

        var (pages, links, broken) = Check();

        Assert.Empty(broken);
        Assert.Equal(4, pages);
        Assert.Equal(5, links);
    }

    [Fact]
    public void MissingPage_IsReported_WithThePageThatLinksIt()
    {
        Page("index.html", "");
        Page("docs/intro/index.html", """<a href="/docs/nope">nope</a>""");

        var broken = Check().Broken;

        var link = Assert.Single(broken);
        Assert.Equal("/docs/intro", link.Page);
        Assert.Equal("/docs/nope", link.Href);
        Assert.Contains("page not found", link.Reason);
    }

    [Fact]
    public void MissingAnchor_IsReported_OnOtherPagesAndTheSamePage()
    {
        Page("index.html", """<a href="/docs/intro#missing">a</a> <a href="#also-missing">b</a> <a href="#">top</a>""");
        Page("docs/intro/index.html", """<h2 id="present">x</h2>""");

        var broken = Check().Broken.OrderBy(b => b.Href, StringComparer.Ordinal).ToList();

        Assert.Equal(2, broken.Count);
        Assert.Equal("#also-missing", broken[0].Href);
        Assert.Contains("\"also-missing\"", broken[0].Reason);
        Assert.Equal("/docs/intro#missing", broken[1].Href);
        Assert.Contains("\"missing\" on /docs/intro", broken[1].Reason);
    }

    [Fact]
    public void DottedAndEncodedIds_MatchExactly()
    {
        Page("index.html", """<a href="/changelog#v0.4.1">ok</a> <a href="/changelog#v0%2E4%2E1">encoded</a> <a href="/changelog#v0.4">near miss</a>""");
        Page("changelog/index.html", """<h2 id="v0.4.1">0.4.1</h2>""");

        var broken = Check().Broken;

        Assert.Equal("/changelog#v0.4", Assert.Single(broken).Href);
    }

    [Fact]
    public void BaseHref_PrefixedLinks_ResolveInsideTheExport()
    {
        Page("index.html", """<a href="/repo/docs/intro">ok</a> <a href="/repo/docs/gone">gone</a> <a href="docs/intro">relative</a> <a href="/other-site/">other</a>""", baseHref: "/repo/");
        Page("docs/intro/index.html", "", baseHref: "/repo/");

        var broken = Check("/repo/").Broken;

        Assert.Equal("/repo/docs/gone", Assert.Single(broken).Href);
    }

    [Fact]
    public void Targets_ResolveToIndexHtml_HtmlExtension_OrFile()
    {
        Page("index.html", """<a href="/docs/">folder</a> <a href="/docs">folder no slash</a> <a href="/about">html</a> <a href="/llms.txt">file</a> <a href="docs/intro.md">md</a>""");
        Page("docs/index.html", "");
        Write("about.html", "");
        Write("llms.txt", "");
        Write("docs/intro.md", "");

        Assert.Empty(Check().Broken);
    }

    [Fact]
    public void RelativeLinks_ResolveAgainstTheBaseHref_NotThePageFolder()
    {
        // The pages carry <base href="/">, so "docs/b" from /docs/a means /docs/b.
        Page("docs/a/index.html", """<a href="docs/b">b</a> <a href="b">wrong</a>""");
        Page("docs/b/index.html", "");

        Assert.Equal("b", Assert.Single(Check().Broken).Href);
    }

    [Fact]
    public void RedirectPages_CountAsPages_AndForwardTheFragment()
    {
        Page("index.html", """<a href="/docs/old#setup">old</a> <a href="/docs/old#nope">old, bad anchor</a>""");
        Write("docs/old/index.html", """<html><head><base href="/" /><meta http-equiv="refresh" content="0; url=docs/new" /></head><body><a href="docs/new">Redirecting…</a></body></html>""");
        Page("docs/new/index.html", """<h2 id="setup">Setup</h2>""");

        var broken = Check().Broken;

        var link = Assert.Single(broken);
        Assert.Equal("/docs/old#nope", link.Href);
        Assert.Contains("on /docs/new", link.Reason);
    }

    [Fact]
    public void ExternalAndSpecialSchemes_AreSkipped()
    {
        Page("index.html", """
            <a href="https://example.com/x">a</a> <a href="//cdn.example.com/y.js">b</a>
            <a href="mailto:hi@example.com">c</a> <a href="tel:+100">d</a> <a href="javascript:void(0)">e</a>
            <img src="data:image/png;base64,AAAA" /> <a>no href</a> <a href="">empty</a>
            """);

        var (_, links, broken) = Check();

        Assert.Empty(broken);
        Assert.Equal(0, links);
    }

    [Fact]
    public void LinksInCodeAndScripts_AreSkipped_ButIdsThereStillCount()
    {
        Page("index.html", """
            <pre><code><a href="/docs/example">example</a></code></pre>
            <p>Inline <code>&lt;a href="/x"&gt;</code> and <code><a href="/also-example">x</a></code></p>
            <script>document.body.innerHTML = '<a href="/from-script">x</a>';</script>
            <!--<a href="/commented">x</a>-->
            <pre id="snippet">x</pre>
            <a href="#snippet">ok</a> <a href="/after-code">counted</a>
            """);

        var broken = Check().Broken;

        Assert.Equal("/after-code", Assert.Single(broken).Href);
    }

    [Fact]
    public void Assets_AreChecked_ExceptPublishOutput()
    {
        Page("index.html", """
            <link rel="stylesheet" href="app.css"><link rel="icon" href="/favicon.png">
            <img src='/img/logo.svg' alt=x><img alt="missing" src="img/gone.png">
            <script src="missing.js"></script>
            <script src="_framework/blazor.web.abc123.js"></script><link href="_content/Lib/lib.css" rel="stylesheet">
            """);
        Write("app.css", "");
        Write("favicon.png", "");
        Write("img/logo.svg", "");

        var broken = Check().Broken.OrderBy(b => b.Href, StringComparer.Ordinal).ToList();

        Assert.Equal(new[] { "img/gone.png", "missing.js" }, broken.Select(b => b.Href));
        Assert.All(broken, b => Assert.Contains("file not found", b.Reason));
    }

    [Fact]
    public void AttributeOrderQuotingAndEntities_AreHandled()
    {
        Page("index.html", """<a class="x" data-a='>' HREF=/docs/a?x=1&amp;y=2#s>a</a> <a title="a > b" href='/docs/missing'>b</a>""");
        Page("docs/a/index.html", """<section ID="s"></section>""");

        Assert.Equal("/docs/missing", Assert.Single(Check().Broken).Href);
    }

    [Fact]
    public void CaseMismatch_IsReported_AsStaticHostsAreCaseSensitive()
    {
        Page("index.html", """<a href="/docs/Intro">x</a>""");
        Page("docs/intro/index.html", "");

        var link = Assert.Single(Check().Broken);
        Assert.Contains("/docs/intro/index.html", link.Reason);
    }

    [Fact]
    public void SameBrokenLinkTwiceOnAPage_IsReportedOnce()
    {
        Page("index.html", """<nav><a href="/gone">x</a></nav><footer><a href="/gone">x</a></footer>""");

        Assert.Single(Check().Broken);
    }
}
