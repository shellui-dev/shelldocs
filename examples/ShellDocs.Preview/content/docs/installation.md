---
title: Installation
description: Get a ShellDocs site running in five minutes.
order: 2
lastUpdated: 2026-12-01
---

# Installation

Get from empty to a live docs site in a few minutes.

## Requirements

- .NET 10 SDK or later

## Create a site

Install the CLI (it's a prerelease, hence `--prerelease`), then scaffold a site from your repo root:

```bash
dotnet tool install -g ShellDocs.CLI --prerelease
shelldocs init
```

`shelldocs init` creates a Blazor Web App in `docs/<RepoFolder>.Docs`, adds the ShellDocs packages, writes starter content under `content/`, and wires `Program.cs` and `App.razor`. Pass a path to put it elsewhere (`shelldocs init site/docs`).

Already have a Blazor project? Run `shelldocs init --attach` inside it instead. It adds the packages and content, and writes a `SHELLDOCS_SETUP.md` with the `Program.cs` / `App.razor` snippets to paste, rather than editing your files.

## Author pages

From the docs project folder, scaffold pages from a template, or just drop `.md` files into `content/docs/`:

```bash
shelldocs add page faq
shelldocs add guide getting-started
shelldocs add component Button
```

## Run

```bash
shelldocs dev
```

The site runs at `http://localhost:5000` (change it with `--port`), with hot reload for `.razor`, `.cs` and `.md` changes.

## Ship

```bash
shelldocs build
```

`shelldocs build` prerenders every page to static HTML in `publish/` (change it with `--output`). Deploy it to GitHub Pages, Cloudflare Pages, Netlify or S3. Useful flags:

- `--base-href /my-repo/` rewrites `<base href>` for sites served from a subpath, and puts `/my-repo` in front of root-relative links (`/docs/introduction` becomes `/my-repo/docs/introduction`).
- `--spa-fallback` copies `index.html` to `404.html`. Without it, `404.html` is the site's own not-found page, which GitHub Pages, Netlify and Cloudflare Pages serve for unknown URLs.
- `--site-url https://shelldocs.shellui.dev` emits `sitemap.xml`, `robots.txt` and `og:` meta tags.
- `--strict-links` fails the build when a page links to a page, anchor or file the export doesn't have. Without it the build only warns; `--no-link-check` skips the check.

In the static output, navigation, sidebar sections and collapse, the mobile menu, the version and package selectors, tabs, preview tabs and menus, the table of contents, the theme toggle, search and code copy all work through `shelldocs.js`. Stateful demo components still need a running Blazor Server app (interactive server rendering). With `EnableLlmsTxt`, the export also has `llms.txt`, `llms-full.txt` and every page as `.md`.

URLs that aren't pages (folders, version roots, unversioned URLs that moved into a version) become redirect pages in the static output, the same redirects the running app answers.

Check the export before deploying with `shelldocs preview`. It serves `publish/` (or `--output`) at `http://localhost:5050` the way static hosts do: folders serve their `index.html`, unknown URLs get `404.html`, and an export built with `--base-href` is served under that path.
