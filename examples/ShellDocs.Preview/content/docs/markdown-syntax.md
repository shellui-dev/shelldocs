---
title: Markdown Syntax
description: How to author content that goes beyond plain markdown.
order: 2
---

# Markdown syntax

ShellDocs takes standard CommonMark markdown (plus tables and other common extensions via Markdig) and adds frontmatter, inline component tags and `razor:preview` fences.

## Frontmatter

Every page starts with a YAML frontmatter block. It's what feeds the navigation graph:

```yaml
---
title: Button
description: Interactive button component
category: Form
order: 10
---
```

With `o.RenderPageTitle = true`, ShellDocs renders `title` as the page's heading and `description` as a lead paragraph, so pages don't need a `# Title` line. A page whose body starts with its own `# Heading` keeps it.

Add `draft: true` to keep a page unpublished. Drafts show (with a **Draft** badge, in the sidebar too) when the app runs in Development, and are left out everywhere otherwise: sidebar, prev/next, search, llms.txt, `shelldocs build` and the sitemap, and their URL is a 404. Set `o.ShowDrafts = true` or `false` to choose yourself. This site has a draft Roadmap page, so you only see it in Development.

`lastUpdated: 2026-12-01` shows *Last updated 1 December 2026* above the prev/next cards (with `o.LastUpdatedFromGit = true`, pages without it take their last commit's date). With `o.EditUrl` set, every page gets an *Edit this page* link there; `editUrl: <url>` points one page elsewhere and `editUrl: false` hides it.

## Standard markdown works

Headings, lists, tables, code fences, images, links — all standard:

- Bullets like this
- Are perfectly normal

## Alerts

GitHub-style alerts are blockquotes whose first line is only `[!NOTE]`, `[!TIP]`, `[!IMPORTANT]`, `[!WARNING]` or `[!CAUTION]`. They render as callouts, the same as `<Callout>`:

```markdown
> [!NOTE]
> Useful information that readers should know, even when skimming.
```

> [!NOTE]
> Useful information that readers should know, even when skimming.

> [!TIP]
> Helpful advice for doing things better or more easily, like running `shelldocs dev`.

> [!IMPORTANT]
> Key information users need to know to achieve their goal.

> [!WARNING]
> Urgent info that needs immediate user attention to avoid problems:
>
> - back up `content/` first
> - then run the [installation](/docs/installation) steps

> [!CAUTION]
> Advises about risks or negative outcomes of certain actions.

Any other blockquote stays a blockquote:

> A plain quote.

## Inline component tags

Reference registered Blazor components mid-content with PascalCase tags, self-closing or with a body. They render live:

<Callout Variant="tip" Title="This is a live component">
Written as a `<Callout>` tag in the middle of this page's markdown.
</Callout>

Unknown tags log a warning and pass through as raw markup. Tags inside inline code (`` `<Callout>` ``) and fenced code blocks stay literal.

## `razor:preview` fenced blocks

A code fence with the info string `razor:preview` renders live in a preview frame with **Preview | Code** tabs, a copy button and a ⋯ menu. Every top-level element in the fence renders, in order:

```razor:preview
<div style="display: flex; gap: 0.75rem; flex-wrap: wrap;">
    <Callout Variant="info" Text="First sibling." />
    <Callout Variant="warning" Text="Second sibling, same frame." />
</div>
```

Attribute values accept Razor forms such as `Variant="ButtonVariant.Destructive"`, `@true` and `[Flags]` values like `Bold | Italic`. Attributes a static preview can't evaluate (`OnClick="Handler"`, `@bind-*`, `@ref`) are skipped with a logged warning. For demos that need `@code`, see `<DemoPreview>` in the README.

### Child content is Razor

Inside a fence, component bodies are Razor markup, not markdown. Elements wrap nested components exactly as written, and nothing is wrapped in `<p>`:

```razor:preview
<Card Title="Nested markup">
    <div style="display: flex; gap: 0.75rem; align-items: center;"><span>Inside a div:</span><Callout Variant="tip" Text="a nested component" /></div>
</Card>
```

Inline component tags in prose (outside a fence) still take markdown bodies.

### Layout

Examples are centred. Add `stretch` to the info string (`razor:preview stretch`) so block-level components such as charts, inputs and tables fill the frame's width, or `scroll` so an example wider than a phone screen scrolls inside the frame instead of spilling past it. A scrolling frame clips popovers, so leave `scroll` off examples that open dropdowns. `<DemoPreview>` and `<ComponentPreview>` take `Layout="stretch"`.

```razor:preview stretch
<Callout Variant="info" Text="This callout fills the frame instead of shrinking to its text." />
```

Preview frames are marked `not-prose`, so the page's typography (paragraph margins, list padding, link underlines) never reaches the components inside. Add the class to any other element that should opt out.

### Generic components

Generic components (`@typeparam TValue`) register under their bare name. Set the type argument the way Razor does, as an attribute named after the type parameter. Attribute values are then coerced to the closed type:

```razor:preview
<div style="display: flex; gap: 0.75rem; flex-wrap: wrap;">
    <ValueBadge TValue="int" Label="Downloads" Value="1200" />
    <ValueBadge TValue="decimal" Label="Price" Value="9.99" />
    <ValueBadge TValue="string" Label="Status" Value="stable" />
</div>
```

Type arguments accept C# spellings (`int`, `int?`, `List<string>`, `MyApp.Models.Product`). Without one, ShellDocs uses `object` when the constraints allow it and logs a warning; a type it can't resolve shows an inline error. `<ComponentPreview Component="ValueBadge" TValue="int" … />` works the same way.
