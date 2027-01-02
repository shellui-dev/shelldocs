using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Hosting;
using ShellDocs.Markdown;

namespace ShellDocs.Components;

public class ShellDocsOptions
{
    public string ContentRoot { get; set; } = "content";
    public string SiteName { get; set; } = "";
    public string? SiteTagline { get; set; }
    public string? GitHubRepo { get; set; }
    // Absolute base URL ("https://shelldocs.dev") for sitemap.xml, robots.txt and
    // og:url in `shelldocs build`; those are skipped when unset.
    public string? SiteUrl { get; set; }
    // Where the preview ⋯ menu's "Report a bug" / "Suggest something" open a new issue
    // (title and body appended as query params). Defaults to GitHubRepo's issues/new;
    // with neither set, those items are hidden.
    public string? IssueTrackerUrl { get; set; }
    // Default note in every preview's toolbar, e.g. "Rendered with ShellUI for Blazor".
    // A preview's own Caption replaces it.
    public string? PreviewCaption { get; set; }
    /* "Edit this page" link under every docs page, e.g.
       "https://github.com/owner/repo/edit/main/docs/content/{path}". {path} is the page's
       file relative to ContentRoot ("docs/v2.0/intro.md"). Frontmatter `editUrl: <url>`
       replaces it for one page, `editUrl: false` hides it. */
    public string? EditUrl { get; set; }
    /* Fills the "Last updated" date from each page's latest commit when its frontmatter
       has no `lastUpdated`. One `git log` for the whole content root, run in the
       background at startup; without git or the repo's history the date is left out.
       A shallow clone dates every page to its one commit. */
    public bool LastUpdatedFromGit { get; set; }
    // Page-level tab rows that drive a code-tab SyncKey site-wide (AddSyncSwitch).
    public List<DocsSyncSwitch> SyncSwitches { get; } = new();

    public string? LogoLight { get; set; }
    public string? LogoDark { get; set; }
    public string? LogoAlt { get; set; }
    public double LogoHeight { get; set; } = 1.375;
    // Rendered as MarkupString — must be trusted content the consumer authored, not user input.
    public string? LogoSvg { get; set; }
    // Colour preset from tokens.css. Overriding the variables in a later stylesheet still wins.
    public ShellDocsTheme Theme { get; set; } = ShellDocsTheme.Graphite;

    // The layouts' data-shelldocs-theme value; null for Graphite, the unmarked default.
    internal string? ThemePresetName => Theme == ShellDocsTheme.Graphite ? null : Theme.ToString().ToLowerInvariant();
    // Renders frontmatter `title` (and `description` as a lead) as the page header
    // when the markdown body doesn't start with its own `# Heading`.
    public bool RenderPageTitle { get; set; }
    public DocsLayoutVariant LayoutVariant { get; set; } = DocsLayoutVariant.TopNav;

    public List<NavLink> PrimaryNav { get; } = new();
    // 0 or 1 entries hides the sidebar package selector entirely.
    public List<DocsPackage> Packages { get; } = new();
    // Fewer than 2 hides the version selector; any entry scopes sidebar, prev/next,
    // search and breadcrumb to the current version.
    public List<DocsVersion> Versions { get; } = new();
    /* Redirects for URLs that aren't pages: content folders and version roots go to
       their first page, unversioned URLs that exist in the latest version go there,
       plus AddRedirect rules. Served by middleware that AddShellDocs registers, and
       written as redirect pages by `shelldocs build`. */
    public bool EnableRedirects { get; set; } = true;
    /* Pages with frontmatter `draft: true`. Shown: in the sidebar, prev/next, search and
       llms.txt, with a Draft badge. Hidden: left out of all of those and answering 404,
       and `shelldocs build` always skips them, whatever this is set to.
       Null shows them when the host environment is Development. */
    public bool? ShowDrafts { get; set; }

    // Set by `shelldocs build` on the app it prerenders, so an export never lists
    // drafts it doesn't contain.
    internal const string ExportEnvironmentVariable = "SHELLDOCS_EXPORT";

    internal bool DraftsShown(IHostEnvironment? environment)
        => DraftsShown(environment, Environment.GetEnvironmentVariable(ExportEnvironmentVariable) == "1");

    internal bool DraftsShown(IHostEnvironment? environment, bool exporting)
        => !exporting && (ShowDrafts ?? environment?.IsDevelopment() ?? false);
    public List<DocsRedirectRule> Redirects { get; } = new();
    // Searched recursively for X.razor to show as <DemoPreview Component="X" />'s source.
    public string? DemoSourceRoot { get; set; }
    // Null until EnableLlmsTxt is called.
    public LlmsTxtOptions? LlmsTxt { get; private set; }
    public List<Type> RegisteredComponents { get; } = new();
    // ShellDocs' own content primitives, filled by AddShellDocs. Registered before
    // RegisteredComponents so a consumer component with the same name wins.
    internal List<Type> BuiltInComponents { get; } = new();
    // Markdown tag name per type, from RegisterComponent<T>(tagName). Last registration wins.
    public Dictionary<Type, string> ComponentAliases { get; } = new();

    public ShellDocsOptions RegisterComponent<T>() where T : ComponentBase
    {
        RegisteredComponents.Add(typeof(T));
        return this;
    }

    public ShellDocsOptions RegisterComponent<T>(string tagName) where T : ComponentBase
    {
        if (string.IsNullOrWhiteSpace(tagName))
            throw new ArgumentException("tagName must be non-empty.", nameof(tagName));
        RegisteredComponents.Add(typeof(T));
        ComponentAliases[typeof(T)] = tagName;
        return this;
    }

    public ShellDocsOptions RegisterComponent(Type type)
    {
        if (!typeof(ComponentBase).IsAssignableFrom(type))
            throw new ArgumentException($"{type.FullName} must derive from ComponentBase.", nameof(type));
        RegisteredComponents.Add(type);
        return this;
    }

    public ShellDocsOptions RegisterComponent(Type type, string tagName)
    {
        if (!typeof(ComponentBase).IsAssignableFrom(type))
            throw new ArgumentException($"{type.FullName} must derive from ComponentBase.", nameof(type));
        if (string.IsNullOrWhiteSpace(tagName))
            throw new ArgumentException("tagName must be non-empty.", nameof(tagName));
        RegisteredComponents.Add(type);
        ComponentAliases[type] = tagName;
        return this;
    }

    // Registers every public, concrete component in the assembly, skipping [ShellDocsIgnore].
    // Generic components register under their bare name and are closed per use (TItem="…").
    public ShellDocsOptions RegisterComponentsFromAssembly<TMarker>(Func<Type, bool>? filter = null)
        => RegisterComponentsFromAssembly(typeof(TMarker).Assembly, filter);

    
    public ShellDocsOptions RegisterComponentsFromAssembly<TMarker>(string namespacePrefix)
    {
        if (string.IsNullOrEmpty(namespacePrefix))
            throw new ArgumentException("namespacePrefix must be non-empty.", nameof(namespacePrefix));
        return RegisterComponentsFromAssembly(typeof(TMarker).Assembly,
            t => t.Namespace is not null && t.Namespace.StartsWith(namespacePrefix, StringComparison.Ordinal));
    }

    public ShellDocsOptions RegisterComponentsFromAssembly(Assembly assembly, string namespacePrefix)
    {
        if (assembly is null) throw new ArgumentNullException(nameof(assembly));
        if (string.IsNullOrEmpty(namespacePrefix))
            throw new ArgumentException("namespacePrefix must be non-empty.", nameof(namespacePrefix));
        return RegisterComponentsFromAssembly(assembly,
            t => t.Namespace is not null && t.Namespace.StartsWith(namespacePrefix, StringComparison.Ordinal));
    }

    public ShellDocsOptions RegisterComponentsFromAssembly(Assembly assembly, Func<Type, bool>? filter = null)
    {
        if (assembly is null) throw new ArgumentNullException(nameof(assembly));
        foreach (var type in DiscoverComponentTypes(assembly))
        {
            if (filter is not null && !filter(type)) continue;
            RegisteredComponents.Add(type);
        }
        return this;
    }

    private static IEnumerable<Type> DiscoverComponentTypes(Assembly assembly)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex)
        {
            // Partially loadable assemblies still expose their resolvable types.
            types = ex.Types.Where(t => t is not null).ToArray()!;
        }
        foreach (var t in types)
        {
            if (t is null) continue;
            if (!t.IsClass || t.IsAbstract) continue;
            if (!t.IsPublic && !t.IsNestedPublic) continue;
            if (!typeof(ComponentBase).IsAssignableFrom(t)) continue;
            if (t.IsDefined(typeof(ShellDocsIgnoreAttribute), inherit: false)) continue;
            yield return t;
        }
    }

    // Segment-aware prefix rule: AddRedirect("/docs/v0.3.0", "/docs/v0.3") also sends
    // /docs/v0.3.0/intro to /docs/v0.3/intro. Permanent rules answer 301, others 302.
    public ShellDocsOptions AddRedirect(string from, string to, bool permanent = true)
    {
        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
            throw new ArgumentException("Redirect paths must be non-empty.");
        Redirects.Add(new DocsRedirectRule(from, to, permanent));
        return this;
    }

    // AddSyncSwitch("platform", "MAUI", "Avalonia"): a tab row under the page header, on
    // pages whose blocks use SyncKey="platform", that picks the tab every <CodeGroup>,
    // <Tabs> and preview code panel with that key shows.
    public ShellDocsOptions AddSyncSwitch(string syncKey, params string[] options)
    {
        if (string.IsNullOrWhiteSpace(syncKey))
            throw new ArgumentException("syncKey must be non-empty.", nameof(syncKey));
        if (options is not { Length: >= 2 })
            throw new ArgumentException("A sync switch needs at least two options.", nameof(options));
        SyncSwitches.Add(new DocsSyncSwitch(syncKey, options));
        return this;
    }

    /* llms.txt (https://llmstxt.org) for AI agents: /llms.txt, /llms-full.txt, every
       page as Markdown at its URL + ".md", the same files under each version root,
       agent instruction files and a page actions menu. `shelldocs build` exports them. */
    public ShellDocsOptions EnableLlmsTxt(Action<LlmsTxtOptions>? configure = null)
    {
        LlmsTxt ??= new LlmsTxtOptions();
        configure?.Invoke(LlmsTxt);
        return this;
    }

    public ShellDocsOptions AddNavLink(string label, string href)
    {
        PrimaryNav.Add(new NavLink(label, href));
        return this;
    }

    public ShellDocsOptions AddNavMenu(string label, params NavMenuItem[] items)
    {
        PrimaryNav.Add(new NavLink(label, "#", Children: items.ToList()));
        return this;
    }

    public ShellDocsOptions AddPackage(string id, string title, string description, string rootUrl, string? iconPath = null)
    {
        Packages.Add(new DocsPackage(id, title, description, rootUrl, iconPath));
        return this;
    }

    // `id` replaces the "{version}" token in package RootUrls.
    public ShellDocsOptions AddVersion(string id, string label, string rootUrl, string? description = null, bool latest = false)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("id must be non-empty.", nameof(id));
        if (string.IsNullOrWhiteSpace(rootUrl))
            throw new ArgumentException("rootUrl must be non-empty.", nameof(rootUrl));
        Versions.Add(new DocsVersion(id, label, rootUrl, description, latest));
        return this;
    }

    public ShellDocsOptions SetLogo(string url, string? alt = null)
    {
        LogoLight = url;
        LogoDark = url;
        if (alt is not null) LogoAlt = alt;
        return this;
    }

    public ShellDocsOptions SetLogo(string lightUrl, string darkUrl, string? alt = null)
    {
        LogoLight = lightUrl;
        LogoDark = darkUrl;
        if (alt is not null) LogoAlt = alt;
        return this;
    }

    public const string BuiltInAliasPrefix = "Docs";

    internal void AddBuiltInComponents(Assembly assembly, Func<Type, bool> filter)
    {
        foreach (var type in DiscoverComponentTypes(assembly))
        {
            if (filter(type) && !BuiltInComponents.Contains(type)) BuiltInComponents.Add(type);
        }
    }

    /* Built-ins first, each also under a "Docs" alias (<DocsCard>) that stays
       reachable when a consumer library shadows the short name; consumer
       registrations last, so they win collisions. */
    internal TypeRegistry BuildTypeRegistry()
    {
        var registry = new TypeRegistry();
        foreach (var type in BuiltInComponents)
        {
            registry.Register(type);
            registry.Register(BuiltInAliasPrefix + type.Name, type);
        }
        // A library shipping both Select and Select<T> keeps <Select> for the non-generic one.
        var nonGenericTags = RegisteredComponents
            .Where(t => !t.IsGenericTypeDefinition && !ComponentAliases.ContainsKey(t))
            .Select(TypeRegistry.TagNameOf)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var type in RegisteredComponents)
        {
            if (type.IsGenericTypeDefinition && !ComponentAliases.ContainsKey(type)
                && nonGenericTags.Contains(TypeRegistry.TagNameOf(type)))
                continue;
            if (ComponentAliases.TryGetValue(type, out var alias))
                registry.Register(alias, type);
            else
                registry.Register(type);
        }
        return registry;
    }
}

public record NavLink(string Label, string Href, List<NavMenuItem>? Children = null);
public record NavMenuItem(string Label, string Href, string? Description = null, string? IconSvg = null);

// IconPath is a raw SVG `d` attribute value on a 24×24 viewBox — not a URL.
// RootUrl may contain the "{version}" token (see DocsPackage.VersionToken).
public record DocsPackage(string Id, string Title, string Description, string RootUrl, string? IconPath = null)
{
    public const string VersionToken = "{version}";
    public bool IsVersioned => RootUrl.Contains(VersionToken, StringComparison.Ordinal);
}

public record DocsVersion(string Id, string Label, string RootUrl, string? Description, bool IsLatest);

public record DocsRedirectRule(string From, string To, bool Permanent = true);

public record DocsSyncSwitch(string SyncKey, IReadOnlyList<string> Options);

// Colour presets: Graphite is the neutral default, the others tint it with one hue.
public enum ShellDocsTheme
{
    Graphite,
    Harbor,
    Lagoon,
    Forest,
    Savanna,
    Ember,
    Jacaranda,
    [Obsolete("Use Graphite.")] Shadcn = Graphite,
    [Obsolete("Never had its own palette. Use Graphite or a colour preset.")] Fuma = Graphite,
    [Obsolete("Never had its own palette. Use Graphite or a colour preset.")] Nextra = Graphite,
}

// TopNav: DocsHeader across the top, sidebar below. Sidebar: no top nav — brand,
// search and collapse live in a floating sidebar.
public enum DocsLayoutVariant
{
    TopNav = 0,
    Sidebar = 1
}
