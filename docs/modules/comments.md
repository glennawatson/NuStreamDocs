# Comments with giscus (`NuStreamDocs.Comments`)

**Package**: `NuStreamDocs.Comments`

## What It Does

Adds a [giscus](https://giscus.app) comment box to the end of each page. giscus stores comments as GitHub Discussions in a repository you choose, so readers sign in with GitHub and you moderate on GitHub.

The comments follow the site's light or dark color scheme, and they switch when a reader uses the theme's palette toggle. They load again after each instant-navigation page change.

## Installation

```bash
dotnet add package NuStreamDocs.Comments
```

Open the giscus setup page, enter your repository, pick a category, and copy the four values it shows: the repository, the repository ID, the category and the category ID.

```csharp
using NuStreamDocs.Comments;

builder.UseGiscus(
    "example/docs"u8,
    "R_kgDOExample"u8,
    "General"u8,
    "DIC_kwDOExample4"u8);
```

## Options

For more control, build a `CommentsOptions` and pass it to `UseGiscus`. Every text value is UTF-8 bytes.

```csharp
var options = CommentsOptions.Create("example/docs"u8, "R_kgDOExample"u8, "General"u8, "DIC_kwDOExample4"u8) with
{
    Mapping = [.. "title"u8],
    Strict = true,
    EnabledByDefault = false,
};

builder.UseGiscus(options);
```

| Option | Default | giscus attribute |
| --- | --- | --- |
| `Repo` | required | `data-repo` |
| `RepoId` | required | `data-repo-id` |
| `Category` | required | `data-category` |
| `CategoryId` | required | `data-category-id` |
| `Mapping` | `pathname` | `data-mapping` |
| `Strict` | `false` | `data-strict` |
| `ReactionsEnabled` | `true` | `data-reactions-enabled` |
| `InputPosition` | `bottom` | `data-input-position` |
| `Language` | `en` | `data-lang` |
| `Loading` | `lazy` | `data-loading` |
| `Theme` | `preferred_color_scheme` | `data-theme` |
| `DarkTheme` | empty | not a giscus attribute; see below |
| `EnabledByDefault` | `true` | not a giscus attribute; see below |

## Themes

With the default `preferred_color_scheme`, the comments use giscus' light theme on the site's default scheme and its dark theme on the `slate` scheme. If the page has no scheme set, the reader's operating system setting decides. The script watches the `data-md-color-scheme` attribute that both Material themes change when a reader toggles the palette, and it sends the new theme to the giscus frame with `postMessage`.

To use your own theme, set `Theme` to a giscus theme name or an HTTPS stylesheet address. Set `DarkTheme` as well to use a different theme in the dark scheme. With only `Theme` set to a name or address, that theme is used in both schemes.

## Choosing Which Pages Get Comments

A page's frontmatter key `comments` decides first:

```yaml
---
comments: false
---
```

When the key is missing, `EnabledByDefault` decides. With the default `true`, every page gets comments. Set it to `false` to show comments only on pages that say `comments: true`.

## Content Security Policy

giscus runs a script from `https://giscus.app` and shows the comments in a frame from the same host. If you use `NuStreamDocs.Csp`, allow both:

```csharp
builder.UseCsp(opts => opts
    .AllowSource("script-src"u8, "https://giscus.app"u8)
    .AllowSource("frame-src"u8, "https://giscus.app"u8));
```

`AllowSource` adds a source to a directive, and it creates `frame-src` when the policy has none. The page's own scripts need no hash because this package ships its script as a file on your site. A policy header or meta tag you write yourself needs the same two entries. If you also use a `connect-src` rule, giscus does not need an entry there, because its requests come from the frame, not from your page.

`NuStreamDocs.Privacy` leaves the giscus script alone. The script is added in the browser, not in the page HTML, so there is nothing for it to download ahead of time.
