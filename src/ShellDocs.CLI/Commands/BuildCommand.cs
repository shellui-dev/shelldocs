using System.Diagnostics;
using System.Text.RegularExpressions;
using ShellDocs.Core;
using Spectre.Console;

namespace ShellDocs.CLI.Commands;

internal static class BuildCommand
{
    public static int Run(string dir, string output, string? baseHref, bool spaFallback, string? siteUrl = null,
        IReadOnlyList<string>? extraUrls = null, LinkCheck links = LinkCheck.Warn)
    {
        var root = Path.GetFullPath(dir);
        var csproj = FindCsproj(root);
        if (csproj is null)
        {
            AnsiConsole.MarkupLine($"[red]error:[/] no .csproj found in [yellow]{root}[/]");
            return 1;
        }

        var contentRoot = Path.Combine(root, "content");
        if (!Directory.Exists(contentRoot))
        {
            AnsiConsole.MarkupLine($"[red]error:[/] no [yellow]content/[/] directory found under [yellow]{root}[/]");
            AnsiConsole.MarkupLine("[dim]shelldocs build needs a docs project with content/ so it can enumerate URLs to prerender.[/]");
            return 1;
        }

        var outputAbs = Path.GetFullPath(Path.Combine(root, output));
        if (ContainsPath(outputAbs, root))
        {
            AnsiConsole.MarkupLine($"[red]error:[/] --output [yellow]{outputAbs}[/] is the project folder or one above it, and build empties it first");
            return 1;
        }
        var publishStage = Path.Combine(root, "obj", "shelldocs-publish");
        var normalizedSiteUrl = siteUrl?.TrimEnd('/');

        AnsiConsole.MarkupLine($"[dim]shelldocs build →[/] [cyan]{Path.GetFileName(csproj)}[/]");
        AnsiConsole.MarkupLine($"[dim]output:[/] [cyan]{outputAbs}[/]");
        if (baseHref is not null)         AnsiConsole.MarkupLine($"[dim]base href:[/] [cyan]{baseHref}[/]");
        if (spaFallback)                  AnsiConsole.MarkupLine("[dim]spa fallback:[/] [cyan]index.html → 404.html[/]");
        if (normalizedSiteUrl is not null) AnsiConsole.MarkupLine($"[dim]site url:[/] [cyan]{normalizedSiteUrl}[/]");
        AnsiConsole.WriteLine();

        // Before publishing: the default output sits inside the project, so publish would
        // pick up the last export (its *.razor.js copies fail the build with BLAZOR106).
        if (Directory.Exists(outputAbs)) Directory.Delete(outputAbs, recursive: true);

        var publishExit = RunPublish(csproj, publishStage);
        if (publishExit != 0) return publishExit;

        // Fill in content/ files publish left out: csprojs using `<Content Update="content/...">`
        // copy meta.json but not .md files, which would prerender every page as "Page not found".
        var publishContent = Path.Combine(publishStage, "content");
        var published = CountFiles(publishContent);
        CopyDirectoryMerging(contentRoot, publishContent);
        var filledIn = CountFiles(publishContent) - published;
        if (filledIn > 0)
            AnsiConsole.MarkupLine($"[dim]content:[/] copied [cyan]{filledIn}[/] file(s) from content/ that publish left out");

        // Home ("/") is served by Home.razor and isn't part of NavigationGraph.
        var urls = new List<string> { "/" };
        NavigationGraph? graph = null;
        try
        {
            graph = NavigationGraphBuilder.Build(contentRoot);
            urls.AddRange(graph.AllUrls);
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]error:[/] failed to read content/ nav graph: {ex.Message}");
            return 1;
        }
        AnsiConsole.MarkupLine($"[dim]prerender:[/] discovered [cyan]{urls.Count}[/] URL(s) from content/");

        var assembly = Path.Combine(publishStage, PrerenderRunner.InferAssemblyName(csproj) + ".dll");
        var routes = File.Exists(assembly) ? RouteDiscovery.PrerenderableRoutes(RouteDiscovery.ReadRouteTemplates(assembly)) : [];
        var added = AddNew(urls, routes);
        if (added > 0) AnsiConsole.MarkupLine($"[dim]prerender:[/] added [cyan]{added}[/] @page route(s) from the app");
        added = AddNew(urls, (extraUrls ?? []).Select(RouteDiscovery.NormalizeUrl));
        if (added > 0) AnsiConsole.MarkupLine($"[dim]prerender:[/] added [cyan]{added}[/] URL(s) from --extra-url");

        Directory.CreateDirectory(outputAbs);

        var result = PrerenderRunner.Run(publishStage, csproj, urls, outputAbs, siteUrl: normalizedSiteUrl, baseHref: baseHref, gitContentRoot: contentRoot);
        if (!result.Success)
        {
            AnsiConsole.MarkupLine("[red]error:[/] prerender did not complete cleanly. Output may be incomplete.");
            return 1;
        }

        var wwwroot = Path.Combine(publishStage, "wwwroot");
        if (Directory.Exists(wwwroot))
        {
            CopyDirectoryMerging(wwwroot, outputAbs);
            AnsiConsole.MarkupLine($"[dim]assets:[/] copied [cyan]wwwroot/[/] into output");
        }
        else
        {
            AnsiConsole.MarkupLine("[yellow]warn:[/] publish/wwwroot/ not found — output may be missing framework assets");
        }

        if (baseHref is not null)
        {
            var patched = RewriteBaseHrefInAllHtml(outputAbs, baseHref);
            AnsiConsole.MarkupLine($"[dim]base-href:[/] rewrote [cyan]{patched}[/] HTML file(s)");
        }
        if (spaFallback)
        {
            var rootIndex = Path.Combine(outputAbs, "index.html");
            if (File.Exists(rootIndex))
            {
                File.Copy(rootIndex, Path.Combine(outputAbs, "404.html"), overwrite: true);
                AnsiConsole.MarkupLine("[dim]spa fallback:[/] wrote 404.html");
            }
        }

        if (normalizedSiteUrl is not null && graph is not null)
        {
            WriteSitemap(outputAbs, normalizedSiteUrl, urls);
            WriteRobots(outputAbs, normalizedSiteUrl);
            var ogCount = InjectOgMeta(outputAbs, normalizedSiteUrl, graph);
            AnsiConsole.MarkupLine($"[dim]seo:[/] sitemap.xml + robots.txt + og meta on [cyan]{ogCount}[/] page(s)");
        }

        try { Directory.Delete(publishStage, recursive: true); } catch { }

        if (!LinkChecker.Run(outputAbs, baseHref, links)) return 1;

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine($"[green]✓[/] built to [cyan]{outputAbs}[/]");
        return 0;
    }

    private static int RunPublish(string csproj, string publishDir)
    {
        AnsiConsole.MarkupLine($"[dim]$[/] [cyan]dotnet publish -c Release -o {publishDir}[/]");
        var psi = new ProcessStartInfo("dotnet") { UseShellExecute = false };
        psi.ArgumentList.Add("publish");
        psi.ArgumentList.Add(csproj);
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("Release");
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(publishDir);

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            AnsiConsole.MarkupLine("[red]error:[/] failed to start dotnet");
            return 1;
        }
        proc.WaitForExit();
        return proc.ExitCode;
    }

    // True when `path` is `dir` or a folder that contains it.
    internal static bool ContainsPath(string path, string dir)
    {
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
        var d = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)) + Path.DirectorySeparatorChar;
        return d.StartsWith(p, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    internal static int AddNew(List<string> urls, IEnumerable<string> candidates)
    {
        var added = 0;
        foreach (var url in candidates)
        {
            if (urls.Contains(url, StringComparer.OrdinalIgnoreCase)) continue;
            urls.Add(url);
            added++;
        }
        return added;
    }

    // Never overwrites — protects prerendered HTML sitting in the output tree.
    private static int CountFiles(string dir)
        => Directory.Exists(dir) ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length : 0;

    internal static void CopyDirectoryMerging(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.GetFiles(source))
        {
            var target = Path.Combine(dest, Path.GetFileName(file));
            if (!File.Exists(target)) File.Copy(file, target);
        }
        foreach (var subdir in Directory.GetDirectories(source))
        {
            CopyDirectoryMerging(subdir, Path.Combine(dest, Path.GetFileName(subdir)));
        }
    }

    /* `baseHref` must include leading + trailing slashes ("/repo-name/"). Root-relative
       links ignore <base href>, so the sidebar, breadcrumb, header, content links and
       favicons ("/docs/intro") get the base put in front too ("/repo-name/docs/intro"). */
    internal static int RewriteBaseHrefInAllHtml(string outputDir, string baseHref)
    {
        var count = 0;
        var prefix = baseHref.TrimStart('/');
        var rootRelative = new Regex(
            @"(\s(?:href|src|data-src)\s*=\s*([""']))/(?!/)" + (prefix.Length > 0 ? "(?!" + Regex.Escape(prefix) + ")" : ""),
            RegexOptions.IgnoreCase);
        foreach (var html in Directory.EnumerateFiles(outputDir, "*.html", SearchOption.AllDirectories))
        {
            var original = File.ReadAllText(html);
            var patched = Regex.Replace(
                original,
                @"<base\s+href\s*=\s*(""[^""]*""|'[^']*'|[^\s>]+)\s*/?>",
                $"<base href=\"{baseHref}\" />",
                RegexOptions.IgnoreCase);
            if (prefix.Length > 0) patched = rootRelative.Replace(patched, "$1" + baseHref);
            if (patched != original)
            {
                File.WriteAllText(html, patched);
                count++;
            }
        }
        return count;
    }

    private static string? FindCsproj(string dir)
    {
        var matches = Directory.GetFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly);
        return matches.Length == 0 ? null : matches[0];
    }

    internal static void WriteSitemap(string outputDir, string siteUrl, IReadOnlyList<string> urls)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">");
        foreach (var url in urls.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var abs = siteUrl + (url.StartsWith('/') ? url : "/" + url);
            sb.Append("  <url><loc>").Append(System.Net.WebUtility.HtmlEncode(abs)).AppendLine("</loc></url>");
        }
        sb.AppendLine("</urlset>");
        File.WriteAllText(Path.Combine(outputDir, "sitemap.xml"), sb.ToString());
    }

    internal static void WriteRobots(string outputDir, string siteUrl)
    {
        var body = $"User-agent: *{Environment.NewLine}Allow: /{Environment.NewLine}Sitemap: {siteUrl}/sitemap.xml{Environment.NewLine}";
        File.WriteAllText(Path.Combine(outputDir, "robots.txt"), body);
    }

    // Adds og:* meta from the nav graph to each prerendered page; pages the graph
    // doesn't know (e.g. "/") are skipped.
    internal static int InjectOgMeta(string outputDir, string siteUrl, NavigationGraph graph)
    {
        var count = 0;
        foreach (var url in graph.AllUrls)
        {
            var node = graph.ResolveByUrl(url);
            if (node is null) continue;
            var htmlPath = UrlToHtmlPath(outputDir, url);
            if (!File.Exists(htmlPath)) continue;

            var html = File.ReadAllText(htmlPath);
            var absUrl = siteUrl + (url.StartsWith('/') ? url : "/" + url);
            var meta = BuildOgBlock(node.Title, node.Description, absUrl);

            var headClose = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            if (headClose < 0) continue;
            var patched = html.Insert(headClose, meta);
            File.WriteAllText(htmlPath, patched);
            count++;
        }
        return count;
    }

    private static string BuildOgBlock(string? title, string? description, string absUrl)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("    <meta property=\"og:type\" content=\"article\" />").Append(Environment.NewLine);
        sb.Append("    <meta property=\"og:url\" content=\"").Append(System.Net.WebUtility.HtmlEncode(absUrl)).Append("\" />").Append(Environment.NewLine);
        if (!string.IsNullOrWhiteSpace(title))
            sb.Append("    <meta property=\"og:title\" content=\"").Append(System.Net.WebUtility.HtmlEncode(title)).Append("\" />").Append(Environment.NewLine);
        if (!string.IsNullOrWhiteSpace(description))
            sb.Append("    <meta property=\"og:description\" content=\"").Append(System.Net.WebUtility.HtmlEncode(description)).Append("\" />").Append(Environment.NewLine);
        return sb.ToString();
    }

    private static string UrlToHtmlPath(string outputDir, string url)
    {
        var trimmed = url.Trim('/');
        if (string.IsNullOrEmpty(trimmed)) return Path.Combine(outputDir, "index.html");
        return Path.Combine(outputDir, Path.Combine(trimmed.Split('/')), "index.html");
    }
}
