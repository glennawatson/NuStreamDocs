# Page Components (`NuStreamDocs.Components`)

**Package**: `NuStreamDocs.Components`

## What It Does

Landing and profile pages often need card grids, rows of badges, headline numbers and timelines. Without a component, each one is hand-written HTML. This package lets you write them as Markdown blocks. It turns each block into HTML before the page renders, so card and timeline bodies stay ordinary Markdown.

The styles use the Material 3 theme's color tokens, with plain fallbacks for other themes. The stylesheet is linked only on pages that use a component.

## Installation

```bash
dotnet add package NuStreamDocs.Components
```

```csharp
using NuStreamDocs.Components;

builder.UseComponents();
```

## Block Syntax

Blocks follow the pymdownx.blocks form:

- **Opener:** `/// name | argument`.
- **Options:** optional `key: value` lines indented by four spaces, straight after the opener.
- **Body:** Markdown.
- **Closer:** a line with the same number of slashes.

A block inside another block uses fewer slashes than its parent. Fenced code is never rewritten, and a block with a name this package doesn't know is left alone.

Every component takes an `attributes` option. It adds classes, an id or other attributes to the outer element, for example `attributes: .featured #intro`.

## Cards

```markdown
//// cards | 3
/// card | Refit
    href: https://github.com/reactiveui/refit
    image: /images/refit.webp
    image-size: 40
    pills:
      - :material-download: **213.5M**
      - Native AOT
Turns a REST API into a C# interface.
///

/// card | Agentic engineering
    icon: :material-robot:
Agents that do real work inside large systems.
///
////
```

`cards` takes an optional column hint of `2`, `3` or `4`. The grid still wraps on narrow screens.

| Card option | Meaning |
|---|---|
| `href` | Makes the whole card a link. The title is the link text, so screen readers announce only the title. |
| `image` | A small logo above the title. `image-size` sets its width and height in pixels. |
| `icon` | An icon shortcode such as `:material-robot:`, or short text such as `AI`, shown in a badge. |
| `pills` | A list of pills shown at the foot of the card, using the pill syntax below. |
| `meta` | A footer line, such as a date. |

## Pills

```markdown
/// pills
- [:material-microsoft: Microsoft MVP **since 2019**](https://mvp.microsoft.com/)
- :material-star:{ .gold } GitHub **[24.4k]{ data-stat="stars" } stars**
- :material-map-marker: Melbourne { .quiet }
///
```

Each list item is one pill:

- **Link:** wrap the item in `[...](url)` to make the pill a link.
- **Value:** `**text**` becomes the bold value.
- **Icon:** a leading icon shortcode becomes the icon.
- **Attributes:**
  - A list touching an icon or a value, as in `:material-star:{ .gold }` or `**9.6k**{ data-stat="x" }`, applies to that element.
  - `[text]{ attrs }` wraps part of a value in a `<span>`.
  - A list after a space at the end of the item applies to the whole pill.

## Stats

```markdown
/// stats
- **570M+** NuGet downloads of the packages I maintain
- **2019** Microsoft MVP every year since
///
```

Each item is a bold value followed by its caption.

## Timeline

```markdown
//// timeline
/// entry | Amazon Web Services · Software Engineer II
    logo: :material-aws:
    when: 2018 to 2019 · Seattle
Built a content submission tool for game artists.

- Created a CloudFormation template generator.
///
////
```

| Entry option | Meaning |
|---|---|
| `logo` | An icon shortcode or short text, shown in a badge beside the entry. |
| `when` | The date line under the title. |

## Safety

Text is HTML-escaped. Attribute names may hold only letters, digits, `-`, `_` and `:`, and event-handler attributes such as `onclick` are dropped, so page text cannot add script.
