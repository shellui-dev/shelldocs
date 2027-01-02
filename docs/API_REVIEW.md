# Public API review for 1.0

A pass over everything the six packages expose publicly, before 1.0 freezes it. After 1.0, removing or reshaping a public type or member needs a major version, while making something internal public later doesn't break anyone. So the rule used here is **when in doubt, hide it**.

The inventory comes from reflection over the Release assemblies of `main` at 0.1.19-alpha (`Assembly.GetExportedTypes()`, public declared members, matched against the generated XML doc files). Protected members and compiler-generated record members are left out.

Recommendations:

- **Keep.** Stable API. Freeze it as is and document it.
- **Internal.** An implementation detail that leaked. Make it `internal`, using `InternalsVisibleTo` where a sibling package or the tests need it (see [cross-package internals](#cross-package-internals)).
- **Hide.** It has to stay public, either because Razor generates component classes as `public` or because a public signature uses the type. Add `[EditorBrowsable(EditorBrowsableState.Never)]` and leave it out of the docs.
- **Experimental.** It has to stay public but shouldn't be frozen. Mark it `[Experimental("SHELLDOCS0001")]` (`System.Diagnostics.CodeAnalysis`, .NET 8+) so consumers who use it get a diagnostic they must suppress, and we stay free to change it in 1.x.
- **Reshape.** Keep the concept but change the name or shape before 1.0.
- **Obsolete/remove.** Remove it at 1.0, or mark it `[Obsolete]` now.

## Summary

| Package | Public types | Public members | Types with XML docs | Members with XML docs |
|---|---:|---:|---:|---:|
| ShellDocs.Core | 17 | 59 | 0 | 0 |
| ShellDocs.Markdown | 13 | 52 | 0 | 0 |
| ShellDocs.Components | 63 | 292 | 0 | 0 |
| ShellDocs.Tokens | 0 (static web assets only) | 0 | n/a | n/a |
| ShellDocs.Templates | 3 | 17 | 0 | 0 |
| ShellDocs.CLI (`shelldocs.dll`) | 0 | 0 | n/a | n/a |
| **Total** | **96** | **420** | **0** | **0** |

There are no `///` comments anywhere under `src/`, because `CS1591` is suppressed in `Directory.Build.props`. Most types already have a good `//` comment above them, so backfilling is mostly a matter of turning those into `/// <summary>`. If the recommendations below are applied first, roughly 30 types and 140 members leave the documented surface.

### Release blockers and top recommendations

1. **Prerelease dependency (1.0 blocker).** `ShellDocs.Components` depends on `ShellIcons.Blazor` 0.1.0-alpha. NuGet has no stable ShellIcons yet (the latest is 0.4.0-beta.1). A stable package with a prerelease dependency raises NU5104, which fails `dotnet pack` once warnings are errors. Fix: ship a stable ShellIcons first, or vendor the handful of icons the chrome uses.
2. **Markdig in the public API.** `MarkdownPipelineFactory.Create()` returns, and `MarkdownRenderer(TypeRegistry, MarkdownPipeline)` takes, a Markdig `MarkdownPipeline`. That ties our 1.x binary contract to Markdig, which is still 0.x and breaks often (we pin 0.38; 0.45 is current). Mark both **Experimental**, or replace them with a ShellDocs-owned hook.
3. **`MarkdownRenderer.LastWarnings` is a race.** The renderer is a DI singleton, and every `Render` call overwrites `LastWarnings`, so concurrent requests read each other's warnings. Add `IReadOnlyList<string> Warnings` to `RenderedDocument` and mark `LastWarnings` `[Obsolete]`.
4. **Rendering machinery is public.** The `Slot` / `ComponentSlot` / `PreviewSlot` / `PreviewNode*` records and the `PreviewFrame` parameters exist so Components can render what Markdown parsed. Make `SlotSplitter`, `RenderPart`, `HtmlPart` and `SlotPart` **Internal**. Mark the slot and node records **Experimental**: they appear in `RenderedDocument.Slots` and `PreviewFrame.Preview`, so they can't be internal.
5. **Reshape `ShellDocsOptions` before freezing it.** Seal it. Expose `List<T>` properties as `IList<T>` (CA1002). Make `RegisteredComponents` and `ComponentAliases` read-only views, since `RegisterComponent*` is the API. Make `BuiltInAliasPrefix` internal: a `const` is compiled into callers.
6. **Remove the obsolete `ShellDocsTheme.Shadcn`, `Fuma` and `Nextra`** at 1.0. They have been obsolete since 0.1.18, and 1.0 is the free moment to drop them.
7. **Internalize services and helpers nobody outside ShellDocs calls:** `ThemeState`, `CodeGroupSyncState`, `DocsRedirects`, `DocsRedirectTarget`, the `MetaJson*` family, `MarkdownPlainText`, `CodeBlockEnhancer`, `DocsPageState.SetDocument`, and most of `DocsVersionResolver`.
8. **ShellDocs.Templates shouldn't be a public library.** Its README says it isn't meant to be referenced, and the CLI already bundles `ShellDocs.Templates.dll` inside its tool package. Make its three types internal with `InternalsVisibleTo` for `ShellDocs.CLI` and the tests, and either stop publishing the package (deprecate it on nuget.org) or publish it without compatibility guarantees.
9. **Cross-package `InternalsVisibleTo` with open version ranges.** Components uses Markdown internals (`RazorTagScanner`), but the dependency in the nuspec is `>= 0.1.19-alpha`. A consumer who upgrades only `ShellDocs.Markdown` can get a `MissingMethodException`. Pin sibling dependencies to the exact version (`[1.0.0]`), or remove the cross-package IVT. This matters more if item 7 adds more of them.
10. **The scaffolded `DocsPage.razor` is the real contract.** `shelldocs init` writes code into every user's project that calls `NavigationGraph.ResolveByUrl`, `NavigationNode.Path` and `Title`, `MarkdownRenderer.RenderFile`, `RenderedDocument`, `<MarkdownContent Document>`, `<DocsNotFound>` and `@layout DocsLayout`. These are the most important members to keep and document. Also consider a built-in page component (`<ShellDocsPage BasePath="/docs" />`) so that boilerplate stops being frozen in user code.
11. **Chrome components that are implementation details:** `DocsSidebarNode`, `DocsSidebarHeader`, `DocsMobileBar`, `DocsPageActions`, `BrandLogo`, `PackageSelector`, `PreviewFrame` and `ThemeToggle.ThemeChanged`. Razor always generates components as `public`, so **Hide** them.
12. **Seal what isn't designed for inheritance:** `ShellDocsOptions`, `NavigationNode`, `NavigationGraph`, `MarkdownRenderer`, `TypeRegistry`, `MetaJson*`, and the records that aren't part of a hierarchy. Sealing after 1.0 is a breaking change.

## ShellDocs.Core

| Type | Recommendation | Reason |
|---|---|---|
| `NavigationGraph` | Keep (seal) | The central model. The scaffolded page calls `ResolveByUrl`, and custom chrome uses `GetBreadcrumb`/`GetPrevNext`. Its public constructor is fine and useful for tests. |
| `NavigationGraphBuilder` | Keep | `Build(contentRoot)` is the one way to build a graph from disk; the CLI and DI use it. |
| `NavigationNode` | Keep (seal); Reshape `Headings` | `Url`/`Title`/`Path`/`Kind`/`Children` are core. Nothing ever sets `Headings`; its comment says Markdown fills it at render time, which isn't true. Remove it, or mark it `[Obsolete]`. |
| `NodeKind` | Keep | `Page`/`Section`/`Divider` covers meta.json's vocabulary. |
| `Heading` | Keep | Returned by `RenderedDocument.Headings` and read by the TOC. |
| `FrontmatterParser`, `ParsedDocument` | Keep | `RenderedDocument.Source` exposes `ParsedDocument`, and frontmatter access is useful in custom pages. Document `GetValue<T>`'s conversion rules. |
| `SearchIndex`, `SearchEntry`, `SearchEntryKind` | Keep (seal `SearchEntry`) | They define the search index JSON the browser reads, and the DI registration exposes `SearchIndex`. |
| `UrlPath` | Internal (IVT to Components and CLI) | A path helper. Consumers have no reason to depend on its exact normalisation rules. |
| `MarkdownPlainText` | Internal | Only `SearchIndex` uses it. |
| `MetaJson`, `MetaJsonEntry`, `MetaJsonPageRef`, `MetaJsonDivider`, `MetaJsonSubsection` | Internal | The `meta.json` *file format* is the public contract, not this DTO family; only `NavigationGraphBuilder` reads it. (Reflection shows the `required`-member constructors as `[Obsolete]`; that marker comes from the compiler, not from us.) |

## ShellDocs.Markdown

| Type | Recommendation | Reason |
|---|---|---|
| `MarkdownRenderer` | Keep (seal); Reshape | `Render`/`RenderFile` are used by the scaffolded page. Mark `LastWarnings` `[Obsolete]` in favour of `RenderedDocument.Warnings` (item 3). Make `ParseRazor` internal: only Components' `SlotRenderer` calls it. Mark the `(TypeRegistry, MarkdownPipeline)` constructor Experimental (item 2). |
| `RenderedDocument` | Keep; add `Warnings` | Passed to `<MarkdownContent Document>` and `DocsPageState.Document`. |
| `TypeRegistry` | Keep (seal) | Needed for standalone rendering (`new MarkdownRenderer(registry)`). Document that it isn't thread-safe while you register, and that it should be configured before first use. `TagNameOf` is the tag-naming rule, so keep it. |
| `TypeCollision` | Keep | Read-only diagnostics from `TypeRegistry.Collisions`. |
| `MarkdownPipelineFactory` | Experimental | Returns a Markdig type (item 2). |
| `CodeBlockEnhancer` | Internal | One step inside `Render`. |
| `Slot`, `ComponentSlot`, `PreviewSlot` | Experimental | They have to stay public because `RenderedDocument.Slots` and `PreviewFrame.Preview` use them, but their shape follows the renderer's needs. |
| `PreviewNode`, `PreviewTextNode`, `PreviewElementNode`, `PreviewComponentNode` | Experimental | Same reason: `PreviewSlot.Nodes` uses them. |

## ShellDocs.Components

### Setup and options

| Type | Recommendation | Reason |
|---|---|---|
| `ServiceCollectionExtensions.AddShellDocs` | Keep; Reshape the class name | The entry point. Rename the class to `ShellDocsServiceCollectionExtensions`: the name only matters for `Class.Method(...)` calls, but renaming it after 1.0 is binary-breaking. Calling `AddShellDocs` twice registers everything twice; guard it or document it. |
| `ShellDocsOptions` | Keep; Reshape (item 5) | Seal it. Expose `List<T>` as `IList<T>`. Make `RegisteredComponents` an `IReadOnlyList<Type>` and `ComponentAliases` an `IReadOnlyDictionary`. Make `BuiltInAliasPrefix` internal. Rename the `EnableRedirects` property, since it clashes with the `EnableLlmsTxt()` method pattern (`AutoRedirects`?). Document `GitHubRepo` as `owner/repo`, not a URL. The options are a plain singleton, not `IOptions<T>`; that's fine, but decide it now, because switching later breaks everything that `@inject`s `ShellDocsOptions`. |
| `LlmsTxtOptions` | Keep | Already sealed and small. `InstallCommandPattern` is a regex string; document that. |
| `NavLink` | Reshape | `List<NavMenuItem>? Children` becomes `IReadOnlyList<NavMenuItem>?`. A mutable list inside a record gives surprising equality. |
| `NavMenuItem`, `DocsVersion`, `DocsRedirectRule`, `DocsSyncSwitch` | Keep (seal) | Plain records that options are made of. |
| `DocsPackage` | Keep; Reshape `IconPath` | Icon conventions are inconsistent: `DocsPackage.IconPath` is SVG path data, while `NavMenuItem.IconSvg` and `Card.IconSvg` are full SVG markup. Pick one. `VersionToken` as a public `const` is fine because the value is part of the URL contract. |
| `ShellDocsTheme` | Keep; remove the obsolete members | Remove `Shadcn`/`Fuma`/`Nextra` at 1.0 (item 6). |
| `DocsLayoutVariant` | Keep | Two clear values. |
| `ShellDocsIgnoreAttribute` | Keep | Consumers need it to opt their own components out of `RegisterComponentsFromAssembly`. |

### State services

| Type | Recommendation | Reason |
|---|---|---|
| `DocsPageState` | Keep; make `SetDocument` internal | Custom layouts read `CurrentNode`/`Prev`/`Next`/`Breadcrumbs`/`Document`/`OnChange`. Only `MarkdownContent` should write it. Its public constructors are only there for DI activation, so register it with a factory and make them internal. |
| `DocsVersionResolver` | Keep a small read surface, make the rest Internal | Keep `Versions`, `HasVersions`, `Current(path)` and `GetVersionHref`. Make the other 15 members internal (`FilterSearch`, `GetSidebarNodes`, `IsHiddenInSidebar`, `InSameScope`, `IsVisibleFrom`, `ResolvePackageRoot`, `SelectPackage`, `PathOf`, …): they are chrome plumbing. |
| `DocsRedirects`, `DocsRedirectTarget` | Internal | They are used by the internal middleware and by `DocsNotFound` (which `@inject`s them through a private property). Rules come in through `AddRedirect`. |
| `ThemeState` (Chrome) | Internal | Only `ThemeToggle` uses it. |
| `CodeGroupSyncState` (Content) | Internal | Only the tab components use it. |
| The `OnChange` events (all three services) | Keep the name | Not the .NET `Changed` convention, but it's the usual Blazor name and it is consistent across all three. |

### Layouts and chrome (Razor components are always `public`)

| Component | Recommendation | Reason |
|---|---|---|
| `Layouts.DocsLayout`, `Layouts.HomeLayout` | Keep | Used by scaffolded pages (`@layout DocsLayout`). |
| `DocsHeader`, `DocsSidebar`, `DocsFooter`, `TableOfContents`, `DocsBreadcrumb`, `PrevNextNav`, `SearchDialog`, `ThemeToggle`, `VersionSelector` | Keep | Documented building blocks for custom layouts, and the example site uses them. |
| `DocsSidebarNode` | Hide | The sidebar's recursive row renderer. |
| `DocsSidebarHeader`, `DocsMobileBar`, `DocsPageActions`, `BrandLogo`, `PackageSelector` | Hide | Pieces of the built-in layouts that take no parameters; nobody places them on their own. |
| `ThemeToggle.ThemeChanged` | Hide | A `[JSInvokable]` callback; it must be public for JS interop. |
| `VersionSelector.Placement` | Reshape (optional) | A string with `sidebar`/`header` values. Fine for Razor, but document the values. |
| `_Imports` | Keep (unavoidable) | Razor generates it as a public class. |

### Content components (written in Markdown)

These are the most visible API: their tag and parameter names appear in users' `.md` files, so a rename there breaks content, not just code.

| Component | Recommendation | Reason |
|---|---|---|
| `Callout` | Keep | Keep `Variant` a string (Markdown attributes are strings), but document the accepted values and the fallback. |
| `Card`, `CardGrid`, `LinkCard` | Keep | See the icon-naming note under `DocsPackage`. |
| `Steps`, `Step` | Keep | |
| `Tabs`, `Tab` | Keep | `Tabs` is the only content component with a `Class` parameter. Consider adding `Class` plus `[Parameter(CaptureUnmatchedValues = true)]` attributes to all of them; that can be done in 1.x. |
| `CodeGroup`, `CodeTab` | Keep | |
| `FileTree`, `FileTreeItem` | Keep | |
| `TypeTable`, `TypeRow`, `AutoTypeTable` | Keep | |
| `SyncSwitch` | Keep | Document the format of `Options` (a delimited string). |
| `ComponentPreview`, `DemoPreview`, `IframePreview` | Keep; Reshape the details | Hide `ComponentPreview.ExtraProps` and `ChildContentSource`: the slot renderer fills them, and authors don't write them. `IframePreview.Lazy` is a string with three values (`visible`/`click`/`none`); document it, or make it an enum before 1.0. `DemoPreview` and `IframePreview` have `Id`/`Title` but `ComponentPreview` doesn't; align them. |
| `PreviewCodeTab` | Keep | Type of the public `CodeTabs` parameter. |
| `DocsNotFound` | Keep | Used by scaffolded pages. |
| `MarkdownContent` | Keep | Used by scaffolded pages. Document which of `Document` and `Markdown` wins when both are set. |
| `PreviewFrame` | Hide (already `[ShellDocsIgnore]`) | Rendering machinery with 14 parameters, including `PreviewSlot`. |
| `SlotSplitter`, `RenderPart`, `HtmlPart`, `SlotPart` | Internal | Only `MarkdownContent` uses them, and they are plain C#, so this is easy (the tests already have IVT). |

## ShellDocs.Tokens

There are no CLR types. The public API is the CSS custom-property names in `tokens.css` (`--background`, `--primary`, …), the `data-shelldocs-theme` preset values, and the `_content/ShellDocs.Tokens/tokens.css` path. List them in `docs/TOKENS.md` as the stable contract; renaming a variable after 1.0 is a breaking change. The same applies to the `shelldocs-*` CSS classes and `data-*` attributes in Components that sites override.

## ShellDocs.Templates

| Type | Recommendation | Reason |
|---|---|---|
| `ScaffoldTemplates`, `PageTemplates`, `StarterPageTemplate` | Internal (IVT to `ShellDocs.CLI` and the tests) | The CLI is the only consumer, and it bundles this assembly inside its tool package (item 8). |

## ShellDocs.CLI

There are no public types (`Program` and the commands are internal), and the command line is the API. Before 1.0:

- `System.CommandLine` is pinned to 2.0.0-beta5. 2.0.x has been stable on NuGet for a while. It isn't a NuGet blocker, because tools bundle their dependencies, but moving to the stable release is worth doing before freezing the CLI's flags. This touches `Program.cs` and the commands, so do it after the in-flight CLI branch merges.
- Write down the stable command and flag set (`init`, `add`, `dev`, `build`, `preview` and their options), and the exit codes `build` uses for broken links and 404s.

## Cross-package internals

The packages version in lockstep but declare open ranges on each other (`>= x`). Every `InternalsVisibleTo` between two *shipped* assemblies is therefore an unwritten binary contract: today that's Markdown→Components, and it would also cover the Core helpers that item 7 internalizes. Pick one:

- **Pin sibling dependencies exactly.** Packing with `[$(Version)]` ranges between ShellDocs packages means a consumer can't mix versions. It's simple and fits how the packages ship.
- **Keep the internals that cross packages stable.** Treat them as public API in all but name.

IVT to `ShellDocs.Tests` (and to `ShellDocs.CLI`, which bundles its dependencies) doesn't have this problem.

## Documentation backfill

- Turn `CS1591` back on one package at a time as it is documented: remove it from `NoWarn` with a per-project `<NoWarn>$(NoWarn.Replace('CS1591', ''))</NoWarn>`, or move the suppression into the projects that aren't done yet. CI already treats warnings as errors, so a gap fails the build.
- Order: Components options and content components first (what users write), then Core/Markdown, the types the scaffolded page touches (item 10).
- Mark Experimental types with `[Experimental]` and don't document them on the public site.
