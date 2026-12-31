using System.Net;
using System.Text.RegularExpressions;
using Spectre.Console;

namespace ShellDocs.CLI.Commands;

internal enum LinkCheck { Off, Warn, Strict }

/* Checks the internal links of a `shelldocs build` export: each local <a href>, asset
   src/href and #fragment must resolve to a file (or an element id) in the export, the
   way a static host serves it: a file, else the folder's index.html, else {path}.html.
   File names match case-sensitively, as on GitHub Pages and most static hosts. */
internal static class LinkChecker
{
    internal sealed record BrokenLink(string Page, string Href, string Reason);
    internal sealed record Report(int Pages, int Links, IReadOnlyList<BrokenLink> Broken);

    private sealed class Page
    {
        public required string File;      // export-relative, '/'-separated
        public string? Base;              // the page's <base href>
        public string? Refresh;           // a redirect page's <meta http-equiv="refresh"> target
        public readonly HashSet<string> Ids = new(StringComparer.Ordinal);
        public readonly List<(string Value, bool Asset)> Links = new();
    }

    // Prints the result of Check. Returns false when broken links should fail the build.
    public static bool Run(string outputDir, string? baseHref, LinkCheck mode)
    {
        if (mode == LinkCheck.Off) return true;
        var report = Check(outputDir, baseHref);
        if (report.Broken.Count == 0)
        {
            AnsiConsole.MarkupLine($"[dim]links:[/] checked [cyan]{report.Links}[/] link(s) on [cyan]{report.Pages}[/] page(s), none broken");
            return true;
        }

        var level = mode == LinkCheck.Strict ? "[red]error:[/]" : "[yellow]warn:[/]";
        // One entry per broken href, so a bad link in the sidebar or header isn't listed once per page.
        var groups = report.Broken
            .GroupBy(b => (b.Href, b.Reason))
            .Select(g => (g.Key.Href, g.Key.Reason, Pages: g.Select(b => b.Page).Distinct().Order(StringComparer.Ordinal).ToList()))
            .OrderBy(g => g.Pages[0], StringComparer.Ordinal)
            .ThenBy(g => g.Href, StringComparer.Ordinal);
        foreach (var (href, reason, pages) in groups)
        {
            var on = string.Join(", ", pages.Take(5)) + (pages.Count > 5 ? $" and {pages.Count - 5} more" : "");
            AnsiConsole.MarkupLine($"  {level} [cyan]{Markup.Escape(href)}[/] {Markup.Escape(reason)}");
            AnsiConsole.MarkupLine($"         [dim]on {Markup.Escape(on)}[/]");
        }

        var pageCount = report.Broken.Select(b => b.Page).Distinct().Count();
        var summary = $"[cyan]{report.Broken.Count}[/] broken link(s) on [cyan]{pageCount}[/] page(s) (checked {report.Links} link(s) on {report.Pages} page(s))";
        if (mode == LinkCheck.Strict)
        {
            AnsiConsole.MarkupLine($"[red]error:[/] {summary}");
            return false;
        }
        AnsiConsole.MarkupLine($"[yellow]links:[/] {summary}. [dim]--strict-links fails the build on them.[/]");
        return true;
    }

    // `baseHref` is the export's --base-href ("/repo/"); root-relative links carry it.
    public static Report Check(string outputDir, string? baseHref = null)
    {
        var root = Path.GetFullPath(outputDir);
        var siteBase = PreviewCommand.NormalizeBase(baseHref);

        var files = new HashSet<string>(StringComparer.Ordinal);
        var filesIgnoreCase = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
            files.Add(rel);
            filesIgnoreCase.TryAdd(rel, rel);
        }

        var pages = new Dictionary<string, Page>(StringComparer.Ordinal);
        foreach (var file in files.Where(f => f.EndsWith(".html", StringComparison.OrdinalIgnoreCase)))
            pages[file] = Parse(file, File.ReadAllText(Path.Combine(root, file)));

        var broken = new List<BrokenLink>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var checkedLinks = 0;
        foreach (var page in pages.Values.OrderBy(p => p.File, StringComparer.Ordinal))
        {
            var display = DisplayUrl(page.File);
            foreach (var (href, asset) in page.Links)
            {
                if (IsSkipped(href) || !seen.Add(href)) continue;
                checkedLinks++;
                var reason = CheckLink(page, href, asset);
                if (reason is not null) broken.Add(new BrokenLink(display, href, reason));
            }
            seen.Clear();
        }
        return new Report(pages.Count, checkedLinks, broken);

        string? CheckLink(Page page, string href, bool asset)
        {
            string? target;
            string? fragment;
            if (href.StartsWith('#'))
            {
                target = page.File;
                fragment = Uri.UnescapeDataString(href[1..]);
            }
            else
            {
                var resolved = ResolveUrl(page, href);
                if (resolved is null) return null; // outside the base path: another site on this host
                (target, var caseMatch) = ResolveFile(resolved.Value.Path);
                if (target is null)
                {
                    var what = asset ? "file not found" : "page not found";
                    return caseMatch is null ? what : $"{what} (the export has /{caseMatch}; static hosts match case)";
                }
                fragment = resolved.Value.Fragment;
            }
            if (string.IsNullOrEmpty(fragment) || fragment.Equals("top", StringComparison.OrdinalIgnoreCase)) return null;

            // Follow redirect pages: they forward the fragment to their target.
            for (var hops = 0; hops < 5 && pages.TryGetValue(target, out var p) && !p.Ids.Contains(fragment) && p.Refresh is not null; hops++)
            {
                var next = ResolveUrl(p, p.Refresh);
                var file = next is null ? null : ResolveFile(next.Value.Path).File;
                if (file is null) break;
                target = file;
            }
            if (!pages.TryGetValue(target, out var targetPage)) return null; // not HTML: no ids to check
            return targetPage.Ids.Contains(fragment) ? null : $"no element with id \"{fragment}\" on {DisplayUrl(target)}";
        }

        // Export-relative path (unescaped) and fragment of a link, or null when it
        // points outside the site's base path.
        (string Path, string? Fragment)? ResolveUrl(Page page, string href)
        {
            var pageUrl = new Uri(Origin, siteBase + PageUrl(page.File));
            var baseUri = page.Base is null ? pageUrl : new Uri(pageUrl, page.Base);
            if (!Uri.TryCreate(baseUri, href, out var abs)) return ("\0" + href, null);
            var path = Uri.UnescapeDataString(abs.AbsolutePath);
            if (path + "/" == siteBase) path = siteBase;
            if (!path.StartsWith(siteBase, StringComparison.Ordinal)) return null;
            var fragment = abs.Fragment.Length > 1 ? Uri.UnescapeDataString(abs.Fragment[1..]) : null;
            return (path[siteBase.Length..], fragment);
        }

        (string? File, string? CaseMatch) ResolveFile(string path)
        {
            string[] candidates = path.Length == 0 || path.EndsWith('/')
                ? [path + "index.html"]
                : [path, path + "/index.html", path + ".html"];
            foreach (var c in candidates)
                if (files.Contains(c)) return (c, null);
            foreach (var c in candidates)
                if (filesIgnoreCase.TryGetValue(c, out var actual)) return (null, actual);
            return (null, null);
        }
    }

    private static readonly Uri Origin = new("http://shelldocs.invalid/");

    // Comments and raw-text elements are matched whole, so markup inside them
    // (`<a>` in a script string, Blazor's `<!--Blazor:{…}-->` markers) is never read as tags.
    private static readonly Regex Token = new(
        """
        <!--[\s\S]*?(?:-->|$)
        |<(?<raw>script|style|textarea|title)\b(?<attrs>(?>[^>"']+|"[^"]*"|'[^']*')*)>[\s\S]*?(?:</\k<raw>\s*>|$)
        |<(?<close>/)?(?<name>[a-zA-Z][a-zA-Z0-9:-]*)(?<attrs>(?>[^>"']+|"[^"]*"|'[^']*')*)>
        """,
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace);

    private static readonly Regex Attribute = new(
        @"(?<name>[^\s=/>""']+)(?:\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s>""']+)))?",
        RegexOptions.Compiled);

    private static readonly Regex RefreshUrl = new(@"^\s*\d*\s*[;,]?\s*url\s*=\s*['""]?(?<url>[^'""]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static Page Parse(string file, string html)
    {
        var page = new Page { File = file };
        var codeDepth = 0; // inside <pre> or <code>: links there are examples, not links
        foreach (Match m in Token.Matches(html))
        {
            if (m.Value.StartsWith("<!--", StringComparison.Ordinal)) continue;
            var name = (m.Groups["raw"].Success ? m.Groups["raw"].Value : m.Groups["name"].Value).ToLowerInvariant();
            var isCode = name is "pre" or "code";
            if (m.Groups["close"].Success)
            {
                if (isCode && codeDepth > 0) codeDepth--;
                continue;
            }

            var attrs = ParseAttributes(m.Groups["attrs"].Value);
            if (attrs.TryGetValue("id", out var id) && id.Length > 0) page.Ids.Add(id);
            if (name == "a" && attrs.TryGetValue("name", out var anchor) && anchor.Length > 0) page.Ids.Add(anchor);

            switch (name)
            {
                case "base" when attrs.TryGetValue("href", out var b):
                    page.Base ??= b;
                    break;
                case "meta" when attrs.TryGetValue("http-equiv", out var equiv) && equiv.Equals("refresh", StringComparison.OrdinalIgnoreCase)
                                 && attrs.TryGetValue("content", out var content):
                    var url = RefreshUrl.Match(content);
                    if (url.Success && url.Groups["url"].Value.Length > 0) page.Refresh = url.Groups["url"].Value.Trim();
                    break;
                case "a" or "area" when codeDepth == 0 && attrs.TryGetValue("href", out var href):
                    page.Links.Add((href, false));
                    break;
                case "iframe" when codeDepth == 0 && attrs.TryGetValue("src", out var frame):
                    page.Links.Add((frame, false));
                    break;
                case "link" when codeDepth == 0 && attrs.TryGetValue("href", out var linkHref):
                    page.Links.Add((linkHref, true));
                    break;
                case "img" or "script" or "source" or "video" or "audio" or "track" or "embed"
                    when codeDepth == 0 && attrs.TryGetValue("src", out var src):
                    page.Links.Add((src, true));
                    break;
            }

            if (isCode && !m.Value.EndsWith("/>", StringComparison.Ordinal)) codeDepth++;
        }
        return page;
    }

    private static Dictionary<string, string> ParseAttributes(string attrs)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match a in Attribute.Matches(attrs))
            result.TryAdd(a.Groups["name"].Value, WebUtility.HtmlDecode(a.Groups["value"].Value).Trim());
        return result;
    }

    // External (scheme:, //host), and paths the publish step itself writes.
    internal static bool IsSkipped(string href) =>
        href.Length == 0
        || href.StartsWith("//", StringComparison.Ordinal)
        || Scheme.IsMatch(href)
        || FrameworkPath.IsMatch(href);

    private static readonly Regex Scheme = new(@"^[a-zA-Z][a-zA-Z0-9+.\-]*:", RegexOptions.Compiled);

    // `_framework/` and `_content/` come from publish; under .NET 10's @Assets their
    // URLs are fingerprinted and don't match file names on disk.
    private static readonly Regex FrameworkPath = new(@"^(?:\.?/)?(?:[^?#]*/)?_(?:framework|content)/", RegexOptions.Compiled);

    // "docs/intro/index.html" → "docs/intro/"; "404.html" → "404.html".
    private static string PageUrl(string file) =>
        file == "index.html" ? "" : file.EndsWith("/index.html", StringComparison.Ordinal) ? file[..^"index.html".Length] : file;

    private static string DisplayUrl(string file)
    {
        var url = "/" + PageUrl(file);
        return url.Length > 1 ? url.TrimEnd('/') : url;
    }
}
