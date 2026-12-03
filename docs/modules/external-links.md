# External Links (`NuStreamDocs.ExternalLinks`)

**Package**: `NuStreamDocs.ExternalLinks`

## What It Does

Readers should know when a link leaves your site. This package finds links to other sites in your page content and:

- adds `target="_blank"` so they open in a new tab,
- merges `noopener noreferrer` into `rel`,
- adds a visually hidden "(opens in a new tab)" note that screen readers read after the link text,
- adds the class `nd-external`, and optionally a small arrow icon drawn by CSS.

It works like Astro's `rehype-external-links`.

## Installation

```bash
dotnet add package NuStreamDocs.ExternalLinks
```

```csharp
using NuStreamDocs.ExternalLinks;

builder.UseExternalLinks();
```

## Which Links Count As External

A link is external when its `href` starts with `http://`, `https://` or `//`, and its host is not the site's own host.

- The site's own host comes from `site_url`. Without a site URL, every absolute link counts as external.
- Relative links, `#anchors`, `mailto:` and `tel:` links are never touched.
- Host names are compared without case, port or user info.
- The plugin works on the page content before the theme adds the header, navigation and footer, so those stay as they are.
- Links inside `<pre>` and `<code>` are left alone.

## Existing Attributes

- A link with `target="_blank"` keeps it. `rel` and the hidden label are still added.
- A link with any other `target`, such as `_self`, is left alone.
- An existing `rel` is merged: `rel="nofollow"` becomes `rel="nofollow noopener noreferrer"`, with no duplicate tokens.
- An existing `class` gets `nd-external` added to it.

## Options

```csharp
builder.UseExternalLinks(ExternalLinksOptions.Default with
{
    AddIcon = true,
    InternalHosts = ["docs.example.com"u8.ToArray()],
});
```

| Option | Default | Meaning |
|---|---|---|
| `AddTarget` | `true` | Add `target="_blank"`. When `false`, no target and no hidden label are added. |
| `Rel` | `noopener noreferrer` | `rel` tokens merged into every external link. Empty leaves `rel` alone. |
| `HiddenLabel` | `(opens in a new tab)` | Text for screen readers. Empty adds none. |
| `AddIcon` | `false` | Add the `nd-external--icon` class, which draws a small arrow after the link. |
| `SkipClasses` | `no-external` | Links with any of these classes are skipped. |
| `InternalHosts` | none | More host names to treat as internal, such as a sibling docs site. |

To skip one link in Markdown, add the skip class with an attribute list: `[Docs](https://example.com){ .no-external }`.

## Styling

The stylesheet hides the label from sight but not from screen readers, and draws the icon. It is linked only on pages that have a processed link. Override `.nd-external--icon::after` to change the icon.
