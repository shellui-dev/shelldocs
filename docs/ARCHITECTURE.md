# ShellDocs Architecture

How ShellDocs works today, for contributors. For the original product design see [DESIGN.md](DESIGN.md); for release history see [CHANGELOG.md](../CHANGELOG.md).

---

## Overview

A ShellDocs site is a Blazor Web App (the example and the `shelldocs init` scaffold use interactive Server rendering with prerendering) plus a `content/` folder of markdown.

```
startup ─ AddShellDocs(options)
          ├─ NavigationGraphBuilder.Build(content/)   → NavigationGraph   (singleton)
          ├─ SearchIndex.FromGraph(graph)             → SearchIndex       (singleton, in memory)
          ├─ options.BuildTypeRegistry()              → TypeRegistry      (built-ins, then consumer components)
          └─ MarkdownRenderer, DocsVersionResolver                         (singletons)

request ─ /docs/{*Path} page (consumer-owned)
          ├─ NavigationGraph.ResolveByUrl(url)        → NavigationNode (its .md path)
          ├─ MarkdownRenderer.RenderFile(path)        → RenderedDocument (HTML + slot list + headings)
          └─ <MarkdownContent Document="…" />         → HTML parts + live components, inside DocsLayout

browser ─ shelldocs.js  delegated chrome handlers (sidebar, selectors, tabs, previews, mobile nav, TOC)
          Shiki          syntax highlighting into JS-owned siblings of the code blocks

static  ─ shelldocs build: dotnet publish → run the app → prerender every graph URL to index.html files
```

Everything a reader clicks in the chrome is server-rendered with its initial state in data attributes and switched by `shelldocs.js`, so the same HTML works under a live Blazor runtime and on a static host. See [Client-side chrome](#client-side-chrome-shelldocsjs).

---

## Package boundaries

### `ShellDocs.Core`

Framework-agnostic building blocks; no Blazor dependency. Depends on Markdig, YamlDotNet.

- `NavigationNode` — `Url`, `Title`, `Description`, `Category`, `Order`, `Path`, `Kind` (Page / Section / Divider), `IsDraft`, `Frontmatter` (the page's whole frontmatter), `Parent`, `Children`.
- `NavigationGraphBuilder.Build(contentRoot, includeDrafts = false)` → `NavigationGraph` — `ResolveByUrl`, `GetPrevNext` (optionally scoped), `GetBreadcrumb`, `FindFolder`, `FirstPageUnder`, `Flatten`, `AllUrls`.
- `MetaJson` — `meta.json` model (`title`, `pages`, `hidden`).
- `FrontmatterParser.Parse(markdown)` → `ParsedDocument(Frontmatter, Body)`.
- `SearchIndex.FromGraph(graph[, readHeadings])` → page and h2/h3 heading entries; `MarkdownPlainText` extracts page body text.
- `UrlPath` — segment-aware path helpers (`Normalize`, `IsUnder`, `RelativeTo`, `Combine`).

### `ShellDocs.Markdown`

Turns markdown into HTML plus typed component slots. Depends on `ShellDocs.Core`, Markdig, YamlDotNet.

- `MarkdownRenderer.Render(markdown)` / `RenderFile(path)` → `RenderedDocument(Html, Slots, Source, Headings)`; `ReadHeadings(markdown)` returns the same headings without rendering; `LastWarnings` holds unknown/unclosed tag warnings.
- `Slot` records: `ComponentSlot` (inline tag) and `PreviewSlot` (razor:preview fence, with parsed `Nodes`).
- `TypeRegistry` — tag name → component type; records `Collisions`.
- `MarkdownPipelineFactory`, `AlertExtension` (`UseShellDocsAlerts`), `CodeBlockEnhancer`, `HeadingExtractor`.

### `ShellDocs.Components`

The Razor class library everyone references. Depends on `ShellDocs.Core`, `ShellDocs.Markdown`, `ShellDocs.Tokens`, `ShellIcons.Blazor` and the ASP.NET Core shared framework (it reads content from disk and runs middleware, so it's server-side).

- `AddShellDocs(options)` and `ShellDocsOptions`.
- Layouts: `DocsLayout` (`TopNav` / `Sidebar` variants), `HomeLayout`.
- Chrome: `DocsHeader`, `DocsSidebar`, `DocsSidebarHeader`, `DocsMobileBar`, `PackageSelector`, `VersionSelector`, `DocsBreadcrumb`, `DocsPageMeta`, `PrevNextNav`, `TableOfContents`, `SearchDialog`, `ThemeToggle`, `DocsFooter`, `BrandLogo`.
- Content primitives (auto-registered for markdown): `Callout`, `Card`, `CardGrid`, `LinkCard`, `Steps`/`Step`, `FileTree`/`FileTreeItem`, `Tabs`/`Tab`, `CodeGroup`/`CodeTab`, `TypeTable`/`TypeRow`, `AutoTypeTable`, `ComponentPreview`, `DemoPreview`.
- Render machinery (`[ShellDocsIgnore]`, not reachable from markdown): `MarkdownContent`, `PreviewFrame`.
- Services: `DocsPageState` (scoped), `DocsVersionResolver` and `DocsRedirects` (singletons), plus the redirect middleware.
- `wwwroot/shelldocs.js` and `wwwroot/shelldocs-theme.css`.

### `ShellDocs.Tokens`

One static asset, `tokens.css`: the CSS variables every component reads. See [TOKENS.md](TOKENS.md).

### `ShellDocs.CLI` / `ShellDocs.Templates`

The `shelldocs` global tool and the file content it writes. See [CLI](#cli).

---

## Service registration

`AddShellDocs` (in `ServiceCollectionExtensions.cs`):

1. Builds `ShellDocsOptions` and runs the consumer's `configure` callback.
2. Registers the scoped chrome state (`ThemeState`, `CodeGroupSyncState`, `DocsPageState`).
3. Adds every component in `ShellDocs.Components.Content` as a built-in.
4. Registers singletons: `TypeRegistry` (built lazily from the options, collisions logged), `MarkdownRenderer`, `NavigationGraph` (empty graph if `ContentRoot` doesn't exist), `SearchIndex`, `DocsVersionResolver`.

Registering components after `AddShellDocs` still works because the registry is built on first resolve.

### Type registry precedence

Built-ins are registered first, each also under a `Docs` alias (`Card` and `DocsCard`); consumer components are registered last. On a tag-name collision the consumer component wins and the built-in stays reachable through its alias. `TypeRegistry.Collisions` records every re-pointed tag; an overridden built-in is logged at information level, two consumer components claiming one tag at warning level. `RegisterComponent<T>("Alias")` registers a type only under the alias.

---

## Markdown pipeline

`MarkdownRenderer.Render`:

1. **Frontmatter** — `FrontmatterParser` splits the YAML block from the body.
2. **Slot extraction** (`SlotExtractor`):
   - Fenced code blocks and inline code spans are masked so tag scanning never sees them.
   - `razor:preview` fences are parsed by `PreviewParser` into a `PreviewSlot` and replaced with a placeholder `<div data-shelldocs-slot="preview" …>`.
   - Inline PascalCase tags that resolve in the `TypeRegistry` become `ComponentSlot`s with their attributes and raw child markup, replaced with a placeholder. Unknown tags pass through as raw markup with a warning.
   - Masks are restored, both in the document and inside each component's child markup.
3. **Markdig** renders the result (pipe/grid tables, auto heading ids, autolinks, task lists, emphasis extras, footnotes, diagrams, media links, soft-line-as-hard-line, GitHub alerts).
4. `HeadingExtractor` collects headings for the TOC, taking each id from the one Markdig's auto-identifier pass put on the heading (`v0.4.1`, `cant-evaluate`, `tabs-1` for a second "Tabs"), so TOC links and search anchors always match the tags; `CodeBlockEnhancer` wraps each `<pre><code>` with the language badge and copy button.

### Alerts

`AlertExtension` handles GitHub alerts: a top-level blockquote whose first line is only `[!NOTE]`, `[!TIP]`, `[!IMPORTANT]`, `[!WARNING]` or `[!CAUTION]` (any case). An inline parser on `[` consumes the marker line and tags the `QuoteBlock`; a `QuoteBlockRenderer` subclass writes tagged quotes as `<Callout>`'s markup (variant info, tip, info, warning, danger; title Note, Tip, Important, Warning, Caution; plus `data-shelldocs-alert="note"` …) and every other quote as a `<blockquote>`. `Callout.razor.css` is compiled with the fixed scope `shelldocs-callout` (`CssScope` in the csproj), and the alert HTML carries that attribute, so both share one stylesheet; a test compares the two. The search body drops the marker line; llms.txt keeps the source as written.

Placeholders plus a slot list keep everything at render time: no generated Razor source and no build step. `SlotSplitter` later cuts the HTML at the placeholders.

### Attribute parsing

`RazorTagScanner` is a linear, quote-aware tag reader: it keeps full attribute names (`@bind-Value`, `@onclick:preventDefault`) and skips balanced `@( … )` expressions, so values like `OnClick="@(() => x > y)"` don't break the tag.

### `razor:preview` fences

`PreviewParser` turns the fence into ordered nodes: component nodes (registered capitalised tags; their children kept raw and parsed the same way, as Razor, when the component renders), element nodes (HTML, including unregistered capitalised tags) and text. `@code { }` / `@functions { }` blocks, `@* *@` comments and directive lines (`@using`, `@inject`, …) are skipped for rendering but stay in the Code tab. With no registered component, a fence holding an unregistered capitalised tag carries an `Error`, rendered as a red panel instead of a silent code block; one holding only HTML renders it as is (`ComponentType` is null). A fence with no tags at all stays a code block, with a warning. `razor:preview stretch` in the info string sets `PreviewSlot.Layout`.

---

## Component rendering

`MarkdownContent` splits a `RenderedDocument` into HTML parts and slots:

- HTML parts render as `MarkupString`.
- `ComponentSlot` → `<DynamicComponent>` with parameters from `SlotRenderer.BuildParameters`.
- `PreviewSlot` → `<PreviewFrame Id="preview-N">`, where `SlotRenderer.RenderNodes` emits elements and components as real render-tree nodes, so wrappers keep their children under interactive re-renders.

**Generic components** register under their bare name (`TypeRegistry.TagNameOf`) as open definitions. `SlotRenderer.Component` closes one per use with `GenericComponents.Close`, reading attributes named after the type parameters (`TItem="int"`, resolved from C# spellings across loaded assemblies) or falling back to `object`; one it can't close renders a `.shelldocs-render-error` element instead. A non-generic component with the same name keeps the tag.

Component child markup is rendered recursively. Inline tags in prose take markdown bodies (`SlotRenderer.FromMarkup`, dedented first, since Markdig treats 4-space indentation as a code block; as in MDX, a body on the tags' own line renders inline, without a wrapping `<p>`). Inside a `razor:preview` and in `<ComponentPreview>` the body is Razor: `SlotRenderer.FromRazor` parses it with `PreviewParser` and emits real elements, so wrappers around nested components stay intact. Child tags named after a `RenderFragment` parameter (`<Icon>` → `Alert.Icon`) are routed into that slot.

**Parameter coercion.** Attribute values are strings. `BuildParameters` matches them to `[Parameter]` properties case-insensitively and coerces string, bool, char, numeric primitives and enums, accepting Razor forms: a leading `@`, `@( … )`, `Type.Member` enum values, `A | B` flags, numeric suffixes, `@null`. It never throws. Anything static markup can't set is skipped with a logged warning: directive attributes, delegate/`EventCallback` parameters, unsupported types, unparseable values, unknown attributes on components without a `CaptureUnmatchedValues` catch-all, and child content on components without a plain `RenderFragment ChildContent`.

**`PreviewFrame`** is the frame for every example. It carries `not-prose` (every `.shelldocs-prose` rule skips `.not-prose` subtrees) and a `Layout` of `center`, `stretch` or `scroll` (the example scrolls horizontally inside the frame; opt-in because a scroll box clips popovers). Centring uses `safe center`, so an example wider than the frame starts at its left edge. It has a toolbar with Preview | Code tabs, copy and a ⋯ menu (*Open in new tab* → the example's anchor; *Report a bug* / *Suggest something* → new-issue links built by `PreviewLinks` from `IssueTrackerUrl` or `GitHubRepo`). `ComponentPreview` and `DemoPreview` feed it a ready-made `Content` fragment and `Code` string instead of a `PreviewSlot`. `DemoPreview` reads its source from the first `{DemoSourceRoot}/**/X.razor` (shallowest path wins, cached, re-read when the file changes).

**Code variants.** `PreviewFrame.CodeTabs` (`PreviewCodeTab(Label, Code, Language)`) replaces the single source with a `[data-tabs data-tabs-missing]` group: a tab bar, one panel per tab stacked in one grid cell (so the height never changes) and a hidden "Not available on {label} yet" note. In markdown, `DemoPreview`, `ComponentPreview` and `IframePreview` get their raw body as `ChildContentSource` and `CodeTabParser` reads `<CodeTab>` blocks out of it with `RazorTagScanner`, taking each tab's code and language from its first fence (`SlotExtractor.FenceBlock`); `ComponentPreview` passes the rest on as the target's children. `Caption` (or `ShellDocsOptions.PreviewCaption`) is a muted note in the toolbar. `IframePreview` renders `[data-iframe-preview data-src data-lazy]` with an empty iframe that `shelldocs.js` fills. `MarkdownContent` adds a `<SyncSwitch>` (a panel-less `[data-tabs data-tabs-switch]` group) for each `AddSyncSwitch` key the page's blocks use, under the page header or above the first such block.

**`DocsPageState`** (scoped) is fed by `MarkdownContent` and recomputes current node, prev/next and breadcrumbs on navigation, so the layout chrome needs no per-page wiring.

**`DocsPageMeta`** sits between the page and `PrevNextNav` in `DocsLayout`, on graph pages only (never the not-found view). Its *Edit this page* link is `ShellDocsOptions.EditUrl` with `{path}` replaced by the page's file relative to `ContentRoot` (forward slashes, each segment escaped, version folders included: `docs/v2.0/intro.md`); frontmatter `editUrl: <url>` replaces the template (`{path}` still works) and `editUrl: false` hides it. *Last updated* comes from frontmatter `lastUpdated` (ISO 8601 only; anything else is ignored, `false` hides it), else, with `LastUpdatedFromGit`, from `GitLastUpdated`: one `git -C <content root> log --format=%x1e%cI --name-only --relative` started by an `IStartupFilter` and parsed once, the first date per file being its latest. No git, no repository, a non-zero exit or a 30 s timeout leave the map empty. `shelldocs build` sets `SHELLDOCS_GIT_CONTENT_ROOT` to the project's `content/`, since the app it prerenders runs from a git-ignored copy under `obj/`. Dates render as `<time datetime="2026-12-01">1 December 2026</time>`, culture-invariant.

---

## Navigation graph

`NavigationGraphBuilder.Build(contentRoot)` walks the folder tree:

- Every `.md` file is a page; `index.md` takes the folder's URL. Frontmatter supplies `title` (else derived from the slug), `description`, `category`, `order`, `draft`; `editUrl` and `lastUpdated` are read by `DocsPageMeta`.
- Pages with `draft: true` are left out unless `includeDrafts` is set, and a folder holding only drafts goes with them. `AddShellDocs` passes `ShellDocsOptions.ShowDrafts`, which defaults (null) to "the host environment is Development". Everything else follows the graph: a hidden draft is missing from the sidebar, prev/next, search, redirects and llms.txt, and its URL renders `<DocsNotFound>`. `shelldocs build` builds its own graph with the default, so it never prerenders drafts or lists them in `sitemap.xml`, and it sets `SHELLDOCS_EXPORT=1` on the app it prerenders, which hides drafts whatever `ShowDrafts` says, so search.json and llms.txt in the export match its pages. Shown drafts carry `IsDraft`: the sidebar adds a Draft badge (`data-draft="true"`), and `MarkdownContent` puts one above the title of a page whose frontmatter has `draft: true`.
- Every subfolder is a section titled from its name. Folder names keep their dots (`v0.2.1`).
- A folder's section takes the `title` from its own `meta.json`, else one made from the folder name.
- Titles made from a slug or folder name (`SlugTitle.FromSlug`) capitalise each word, apart from `SlugTitle.KnownWords`: acronyms (`cli` → CLI) and names with inner capitals (`github` → GitHub).
- Without `meta.json`: subfolders first, then pages by `order` and title.
- With `meta.json`: `pages` sets the order for what it lists: a slug, `"---"` for a divider, or `{ "title", "pages" }` for a subsection. Unlisted files and folders are appended alphabetically, and unknown slugs are ignored. `hidden` entries route but stay out of the sidebar and prev/next.

```json
{
  "title": "Components",
  "pages": ["button", "input", "---", { "title": "Data Display", "pages": ["table", "card"] }],
  "hidden": ["drafts"]
}
```

Runtime queries: `ResolveByUrl` is a case-insensitive dictionary lookup on normalized URLs; prev/next walk the flattened visible page list (optionally restricted to a scope); breadcrumbs walk up `Parent`. The graph is built once at startup; `shelldocs dev` restarts the app when content changes.

### Versions

`ShellDocsOptions.Versions` (`AddVersion(id, label, rootUrl, description, latest)`) maps each docs version to a content folder URL. `DocsVersionResolver` (singleton, stateless — the current path is always passed in) answers every version question the chrome asks:

| Question | Answer |
|---|---|
| Current version | Version whose `RootUrl` is a segment-aware prefix of the path, longest wins → else `latest` → else `Versions[0]` |
| Sidebar nodes | Inside a version: that version folder's children. Outside: the whole tree minus version folders (`IsHiddenInSidebar`) |
| Version switch href | Same relative page in the target version → current package's root there → the target version's first page |
| Package href | `{version}` token replaced with the current version's `Id`; a versioned root that isn't a page lands on its first page |
| Prev/next | Restricted to pages in the same version (or both unversioned) |
| Search | Entries in the current version, plus entries outside every version root |
| Breadcrumb | Version folder node removed |

All answers are computed at render time and emitted as plain `<a href>`, so prerendered pages behave identically.

### Redirects

`DocsRedirects` (singleton) maps URLs that aren't pages to a target, computed once from the graph and versions:

- content folders and version roots → their first page, within the folder's version scope (a folder holding version folders → its first unversioned page, else the latest version's);
- unversioned URLs that exist in the latest version → that page;
- `AddRedirect` rules on top: segment-aware prefixes that may chain into the computed redirects. They are the only thing that can redirect an existing page.

`DocsRedirectMiddleware` runs first in the pipeline (added by an `IStartupFilter`, so no `Program.cs` change) and answers 302 for computed redirects or 301 for permanent rules, keeping `PathBase` and the query string. Running before routing is what makes `/docs/v0.2.1` work. It also serves the full map at `/_shelldocs/redirects.json` for `shelldocs build`. `EnableRedirects = false` leaves it out.

---

## Search

`SearchIndex.FromGraph` runs once at startup and keeps everything in memory: one entry per visible page (title, description, section, plain-text body) and one per h2/h3 heading (headings are read from the source if the page hasn't rendered yet, through `MarkdownRenderer.ReadHeadings`, so the anchors are the rendered ids).

Searching happens in the browser, so it's the same on a static host. `DocsSearchIndexMiddleware` (added by an `IStartupFilter`, like the redirects) serves the index at `/_shelldocs/search.json`: `{ versions: [{ id, root, latest }], entries: [{ u, t, d, s, k, b, v }] }`, where `k` is `p` (page) or `h` (heading) and `v` is the id of the version that owns the entry. `shelldocs build` copies that file into the export.

`SearchDialog` renders a hidden template; `DocsLayout` and `HomeLayout` both include one. On Cmd/Ctrl+K or a `[data-search-open]` button, `shelldocs.js` clones it onto `<body>` (outside the DOM Blazor owns, so a circuit starting doesn't close it), fetches the index once, keeps the current version's entries plus those outside every version, and scores them: whole-query and per-token matches against title (strongest), section, description and body; every token must match somewhere. Body-only matches get a ~150-character snippet. Results are links, cloned from the template's `[data-search-row]` rows. `shelldocsSearch.open()` / `.close()` do the same from script.

---

## llms.txt

`o.EnableLlmsTxt(l => …)` registers `LlmsTxtFiles` and `LlmsTxtMiddleware` (an `IStartupFilter` added before the redirects, so a page's `.md` is never redirected and no path reaches the docs page route). The middleware answers `/llms.txt`, `/llms-full.txt`, each version root's `llms.txt` / `llms-full.txt`, `{page URL}.md` and, with `AgentFiles`, `agents/AGENTS.md`, `CLAUDE.md`, `copilot-instructions.md` and `{site}.mdc` at `/` and under each version root. Everything is `text/plain` (some browsers download `text/markdown`); the agent files are attachments. `/_shelldocs/llms.json` lists every path for `shelldocs build`.

- **Scope.** The bare files cover pages outside every version plus the latest version (every page on an unversioned site); a version root's cover that version. Index groups are the page's sidebar sections below the scope's common folder; when unversioned and latest pages are listed together, the latest version's groups carry its label.
- **Header.** `# {SiteName}`, a `>` line (`Summary`, defaulting to `SiteTagline`, plus which version this is and links to the others' `llms.txt`), then the `RulesFile` as written. The index adds each page's description and the first `InstallCommandPattern` match in its code blocks.
- **Agent files.** A `## {SiteName}` section (leading newline, so `>>` appends cleanly): which version the project uses, where `llms.txt` is, and the rules with their headings one level down. The Cursor rule adds `description` / `alwaysApply` frontmatter.
- **Markdown** (`LlmsMarkdown`). Fences and code spans are masked first and come back unchanged (`razor:preview` becomes `razor`). Registered tags are read with `RazorTagScanner` and matched to their type: `Callout` → a blockquote with a bold title (fences inside are quoted too), `Tabs`/`Tab` and `CodeGroup`/`CodeTab` → a bold label per tab, `CardGrid`/`Card`/`LinkCard` → a list, `Steps`/`Step` → numbered bold titles, `FileTree` → a `text` fence, `TypeTable`/`TypeRow`/`AutoTypeTable` → a table, `DemoPreview` → the demo's source, `ComponentPreview` → its markup without the frame attributes, `IframePreview` → a link, `SyncSwitch` → nothing; previews with `<CodeTab>` children show those instead. Any other registered component becomes its text. Root-relative link targets and `href`/`src` attributes become absolute, with `.md` for docs pages. `LlmsMarkdown.HandledTypes` lists every built-in, and a test fails when a new built-in is missing from it.
- **Base URL.** `SiteUrl`, else the request's origin and path base. `shelldocs build` sends `X-ShellDocs-Site-Url` (its `--site-url`) and `X-ShellDocs-Base-Path` (its `--base-href`); the middleware honours them only from loopback, falling back to `SiteUrl`, then root-relative links under the base path.

`DocsPageActions` (rendered first in `MarkdownContent`, floated right of the title, only on graph pages with `PageActions`) is a ⋯ menu: **Copy page** (`[data-page-copy]`), **View as Markdown** (the page's base-relative `.md`), **Open in Claude** / **Open in ChatGPT** (`[data-page-ai]`, the chat URL prefix).

---

## Client-side chrome (`shelldocs.js`)

Chrome that must work without a Blazor runtime follows one contract:

- The server renders the full markup with its initial state in data attributes (`data-open`, `data-tabs-value`, `data-preview-tab`, `data-mobile-open`, `aria-selected`, `hidden`). Nothing uses `@onclick` state.
- `shelldocs.js` attaches document-level delegated listeners as soon as it runs (not on `DOMContentLoaded`, which waits for module scripts), so early clicks and enhanced-navigation DOM swaps are both covered.
- When a Blazor circuit starts it replaces the prerendered DOM. A `MutationObserver` re-applies state chosen before then: preview tabs (per page + frame id), `<Tabs>`/`<CodeGroup>` selections, the mobile nav.

| Feature | Markup | Behaviour |
|---|---|---|
| Sidebar sections | `.sidebar-section[data-open]` | toggle on click, `aria-expanded` kept in step; a closed section's links are `visibility: hidden`, so out of the tab order |
| Package / version selectors, preview and page ⋯ menus | `.pkg` / `.ver` / `.preview-menu` / `.page-actions` `[data-open]` | open on trigger; close on outside click, Escape, tabbing away or option; arrows / Home / End move between options; a ⋯ menu opened from the keyboard focuses its first item. The selectors are disclosures of links (`aria-current` on the selected one), not listboxes |
| Page actions | `.page-actions[data-page-md]`, `[data-page-copy]`, `[data-page-ai]` | Copy page fetches the `.md` (resolved against `<base href>`) into the clipboard through a `ClipboardItem` holding the pending text (Safari's gesture rule), then closes; the chat links get `Read {absolute .md URL} and help me with it.` at load and again on click |
| File links | any same-origin `<a>` to a `.txt` / `.md` / `.mdc` path | a window capture listener stops the click before Blazor's router and enhanced navigation (which would show "Page not found"), so the browser loads the file |
| Preview tabs | `.preview-frame[data-preview-tab]` | Preview / Code; arrow keys; copy reads the source |
| Tabs, CodeGroup, preview code tabs, page switch | `[data-tabs]`, `[data-tab-target]`, `[data-tab-panel]` | switch on click / arrows; `[data-tabs-sync]` groups switch together and persist in `localStorage`; a `[data-tabs-missing]` group without the chosen value shows its `[data-tab-missing]` note; with nothing saved yet, groups follow a `[data-tabs-switch]` for their key |
| Iframe previews | `[data-iframe-preview][data-src][data-lazy]` | sets the iframe's `src` (plus `?theme=`) when visible (IntersectionObserver), on `[data-iframe-run]` or at once; posts `{ type: "shelldocs-theme", theme }` to loaded frames on theme change; a host Blazor reuses for another page (`data-src` or `data-lazy` changed) is unloaded and set up again |
| Mobile nav | page shell `[data-mobile-open]` | hamburger toggles; backdrop, Escape, link or navigation closes; page scroll locked on `<html>`. Below 1024px the open docs drawer gets `role="dialog"` `aria-modal="true"`, takes focus and keeps Tab inside; Escape or the backdrop returns focus to the hamburger |
| Sidebar collapse | page shell `[data-sidebar-collapsed]`, `[data-sidebar-collapse-toggle]` | toggles collapse; remembered in `localStorage` and restored as soon as `shelldocs.js` runs, so the sidebar doesn't flash open |
| TOC | `[data-toc-list][data-toc-ids]`, `.toc-link` hrefs with the page path | IntersectionObserver scroll-spy (plus a scroll check for the page bottom) marking the link `.active` and `aria-current="true"`, re-attached on `enhancedload` and when a render replaces the list or headings or changes `data-toc-ids`; same-page links (`#id` or the page's own path) are handled in a window capture listener: scroll, `replaceState` with the full path, and focus a target that can take it |
| Skip link | `.shelldocs-skip-link` to `#main-content` (`<main tabindex="-1">`), first in both layouts | the same-page handler scrolls to `<main>` and focuses it |
| Announcements | one `[data-shelldocs-live]` polite region on `<body>` | `shelldocsA11y.announce(text)`: code, preview and page copy report success or failure |
| Search | `[data-search-dialog]` template (`role="dialog"` `aria-modal`), `[data-search-open]` | Cmd/Ctrl+K or a button opens a clone of the template and focuses its combobox input; ranks `/_shelldocs/search.json`; arrows, Enter, Escape (focus returns to the opener); Tab stays on the input; the result count goes to `[data-search-status]` |
| Theme | `<html class="dark">`, `[data-theme-toggle]` | inline head script applies the saved / system theme; the toggle flips the class and CSS picks its icon; a `MutationObserver` saves any change (including another library's toggle) and pushes it to `ThemeState`; re-applied after enhanced navigation |

**Not found.** `<DocsNotFound />` is the docs page's not-found view. It answers 404 by setting the status in `Response.OnStarting`: .NET 10 sends an empty body for a page whose status is already 404 unless the app has a `NotFoundPage` or status-code re-execution, so the status has to change only as the headers go out. It carries `data-shelldocs-not-found`, which `shelldocs build` checks for.

**Motion and focus.** `shelldocs-theme.css` cuts every transition and animation (and the view transition) to near zero under `prefers-reduced-motion: reduce`, and `shelldocsA11y.scrollBehavior()` makes script scrolling instant there. Chrome controls without their own focus style get a `--ring` outline from a zero-specificity rule in `@layer base` (preview examples excluded).

`enhancedload` is a Blazor event (`Blazor.addEventListener`), not a DOM event; `shelldocsOnEnhancedLoad(fn)` attaches once `blazor.web.js` has run.

**Syntax highlighting.** Shiki (loaded by the app as `window.__shiki`) never replaces Blazor-owned nodes: the source `<pre>` gets `data-shiki="source"` (hidden by CSS) and the highlighted output goes into a JS-owned `[data-shiki-output]` sibling, re-rendered when the source text changes and removed when its source is gone. `xaml` / `axaml` are highlighted as `xml` and `cs` as `csharp`.

---

## Theming

A neutral, shadcn-shaped palette of CSS variables in `ShellDocs.Tokens/tokens.css` (`:root` and `:root.dark`), called Graphite. Component styles are scoped CSS reading those variables, plus `shelldocs-theme.css` for global prose, code-block and Shiki styling. Restyle by overriding variables in a stylesheet loaded after `tokens.css`.

Colour presets (`ShellDocsOptions.Theme`: Harbor, Lagoon, Forest, Savanna, Ember, Jacaranda) are further blocks in `tokens.css`. `DocsLayout` and `HomeLayout` put `data-shelldocs-theme="harbor"` on their shell (nothing for Graphite), and `:root:has(:where([data-shelldocs-theme="harbor"]))` / `:root.dark:has(…)` set every colour token from it. The `:where()` keeps those rules at the specificity of `:root` / `:root.dark`, so a later stylesheet still overrides them, and the variables sit on `:root`, so the body, previews and the search dialog cloned onto `<body>` follow too. Each preset tints the neutrals with its hue and sets `--primary`, `--accent` / `--accent-foreground` (the active sidebar item) and `--ring`; text pairs are at least 4.5:1 in light and dark.

---

## CLI

- `shelldocs init [path] [--attach] [--dir] [--yes] [--theme graphite|harbor|…]` — create mode runs `dotnet new blazor` (default `docs/<CwdName>.Docs`), adds the packages at the CLI's own version, writes starter content and patches `Program.cs` / `App.razor`. Attach mode augments an existing project and writes `SHELLDOCS_SETUP.md` instead of editing code. Both are idempotent.
- `shelldocs add <component|guide|page> <name> [--force]` — scaffolds a page into `content/docs/`.
- `shelldocs dev [--port 5000]` — `dotnet watch run`, with `content/**/*.md` added to the watch set.
- `shelldocs build [--output publish] [--base-href] [--spa-fallback] [--site-url] [--extra-url …] [--strict-links | --no-link-check]` — see below.
- `shelldocs preview [--output publish] [--port 5050] [--base-href]` — serves an export with Kestrel as static hosts do: a file, else the folder's `index.html`, else `{path}.html`, else `404.html` with a 404. The base path defaults to the export's `<base href>`; responses are `no-cache` so a rebuild shows on reload.

### Static site generation

`shelldocs build`:

1. Empties the output folder (refusing one that is the project folder or above it), so publish never picks up the last export. Then `dotnet publish -c Release` into `obj/shelldocs-publish`, and copies in any `content/` file publish left out (a csproj that copies `meta.json` but not `.md`).
2. Builds the navigation graph and collects every URL (visible and hidden) plus `/`. Adds the app's own `@page` routes, read from the `[Route]` attributes in the published assembly's metadata: those without parameters, apart from the template's `/Error` and `/not-found`. Then adds each `--extra-url`, for pages a parameterised route serves.
3. `PrerenderRunner` starts the published app on a free port, requests each URL and writes `<output>/<path>/index.html`. A URL that answers 404, or renders `<DocsNotFound>`, fails the build.
4. Reads the app's redirect map and writes a redirect page for each source URL without a prerendered page (meta refresh plus `location.replace`, relative to `<base href>`).
5. Requests `/docs/__shelldocs-not-found__` and, if it renders `<DocsNotFound>` with a 404, writes it as `404.html`. The probe's path is blanked and its line hidden; `shelldocs.js` fills in the visitor's path.
6. Copies the app's search index to `_shelldocs/search.json`.
7. With `EnableLlmsTxt`, reads `/_shelldocs/llms.json` and writes each listed file (`llms.txt`, `llms-full.txt`, every page's `.md`, the agent files) at its path. Links use `--site-url`, then the app's `SiteUrl`, else they're root-relative under `--base-href`.
8. Merges the published `wwwroot/` into the output without overwriting prerendered HTML.
9. Optionally rewrites `<base href>` in every HTML file and puts the base in front of root-relative `href`, `src` and `data-src` values (they ignore `<base href>`; protocol-relative and already-prefixed ones are left alone), copies `index.html` to `404.html` (replacing the not-found page), and with `--site-url` writes `sitemap.xml`, `robots.txt` and `og:*` meta.
10. `LinkChecker` scans every exported HTML file. Each local `<a href>` (relative ones resolve against `<base href>`, root-relative ones must carry `--base-href`) must reach a file, a folder's `index.html` or `{path}.html`, matched case-sensitively as static hosts do; a `#fragment` must match an element `id` there exactly, following redirect pages to their target. Local `img`/`script`/`source` `src` and `link href` must exist; `_framework/` and `_content/` (publish output, fingerprinted under `@Assets`) are skipped, as are external URLs, other schemes and links inside `<pre>`, `<code>`, scripts and comments. Broken links are warnings grouped by href, with the pages that use them; `--strict-links` makes them fail the build, `--no-link-check` skips the check.

---

## Testing

`tests/ShellDocs.Tests` (xUnit):

- Unit tests for the graph builder, `meta.json`, frontmatter, search index, URL helpers, versions, the markdown pipeline (slots, previews, code spans, attribute parsing), parameter coercion and the type registry.
- Component render tests: `ComponentRenderHarness` renders components with Blazor's `HtmlRenderer` — the same static HTML a prerendered page ships — and asserts on markup (selectors, sidebar scoping, preview toolbar, tabs, mobile nav).
- CLI tests for `init` (attach mode end-to-end, create-mode patchers against template fixtures), `add` and `build` helpers.

JavaScript behaviour is verified manually in the example app (`examples/ShellDocs.Preview`).

---

## Not building (deliberately)

- **A markdown editor or CMS.** Content is `.md` files in a git repo.
- **A hosted service.** ShellDocs is a NuGet package family; you host the app or its static output.
- **A design system.** ShellDocs ships only the primitives a docs site needs; bring your own component library and register it.
- **i18n**, for now. Content routing is plain folders, so locale-aware resolution can be added later without changing the graph's shape.
