# Page Components (`NuStreamDocs.Components`)

**Package**: `NuStreamDocs.Components`

## What It Does

Landing, profile, guide and review pages often need heroes, buttons, card grids, rows of badges, headline numbers, quotes, timelines, numbered steps, file trees, photo galleries, spec panels and review verdicts. Without a component, each one is hand-written HTML. This package lets you write them as Markdown blocks. It turns each block into HTML before the page renders, so card and timeline bodies stay ordinary Markdown.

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

## Layout Wrappers

Use `container` for a plain `<div>` and `section` for a semantic `<section>`. Neither adds a heading or a layout style. Their bodies can contain ordinary Markdown and nested components.

```markdown
//// container
    attributes: .landing
/// section
    attributes: .features #projects
## Projects

- [Browse the projects](/projects/)
///
////
```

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
| `icon-image` | A local SVG or raster image in the icon badge. It takes precedence over `icon` without changing the separate `image` option. |
| `icon-size` | Square icon badge size in pixels. The default is 40. |
| `pills` | A list of pills shown at the foot of the card, using the pill syntax below. |
| `links` | A list of `[text](url)` links shown in a row at the foot of the card, such as Docs and GitHub. |
| `meta` | A footer line, such as a date. |

Links, pills, code blocks and buttons inside a linked card stay clickable and selectable. Only the rest of the card opens `href`.

## Hero

```markdown
/// hero
    actions:
      - [:material-rocket-launch: Get started](getting-started/index.md)
      - [:fontawesome-brands-github: GitHub](https://github.com/reactiveui)
# ReactiveUI

A family of open-source .NET libraries for building apps.
///
```

The body is ordinary Markdown, so its `#` heading is still the page heading. The first paragraph is styled as a tagline. `actions` uses the button syntax below.

Add an `image` to show a picture beside the text on wide screens and below it on narrow ones:

```markdown
/// hero
    image: /images/portrait.webp
    image-alt: Portrait of the author
    image-size: 460
    image-srcset: /images/portrait-320.webp 320w, /images/portrait.webp 460w
    image-sizes: (min-width: 60em) 18rem, 70vw
    media-pills:
      - :material-map-marker: Melbourne
# Jane Doe

I build developer tools.
///
```

| Hero option | Meaning |
|---|---|
| `image` | The picture's address. |
| `image-alt` | Text for screen readers. Leave it empty for a decorative picture. |
| `image-size` | `460` for a square, or `640x360`, so the browser reserves space before the picture loads. |
| `image-srcset` and `image-sizes` | Smaller copies for small screens, as in the HTML `srcset` and `sizes` attributes. |
| `media-pills` | Pills below the image, using the list syntax below. They stay with the image on narrow screens. |

The hero image is usually the largest thing on the page, so it loads straight away with high priority rather than lazily.

## Buttons

```markdown
/// buttons
- [:material-rocket-launch: Getting started](getting-started/index.md)
- [:material-package-variant: Installation](getting-started/installation.md)
///
```

Each item is a `[text](url)` link and the first one is highlighted. An attribute list touching the link, such as `[Docs](docs.md){ .quiet }`, adds classes or attributes to that button.

## Quote

```markdown
/// quote | Geoffrey Huntley (@GeoffreyHuntley)
    when: May 7, 2018
    source: https://twitter.com/GeoffreyHuntley/status/993271337012121600
I'm extremely excited about us bringing **ReactiveUI** to .NET Core 3.
///
```

The argument is the author and the body is the quote, in Markdown. `source` links the date, or the author when there is no `when`. Use it in place of a social-media embed: it needs no third-party script and still shows the text when the original is deleted.

## Pills

```markdown
/// pills
- [:material-microsoft: Microsoft MVP **since 2019**](https://mvp.microsoft.com/)
- :material-star:{ .gold } GitHub **[24.4k]{ data-stat="stars" } stars**
- :material-map-marker: Melbourne { .quiet }
- ![Pride flag](/images/pride.svg) { .quiet title="Pride" }
- [![](/images/project.svg) Project](https://example.com)
///
```

Each list item is one pill:

- **Link:** wrap the item in `[...](url)` to make the pill a link.
- **Value:** `**text**` becomes the bold value.
- **Icon:** a leading icon shortcode becomes the icon.
- **Image:** a leading Markdown image can replace the icon. Supply alt text for an image-only pill. When a pill has visible text, its image is decorative. Badge images do not open Lightbox.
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
| `logo-image` | A local SVG or raster image in the badge. It is decorative because the entry already has a title. Takes precedence over `logo`. |
| `logo-size` | Square logo badge size in pixels. The default is 40. |
| `when` | The date line under the title. |

## Steps

```markdown
/// steps
1. Install the package.

    ```bash
    dotnet add package NuStreamDocs.Components
    ```

2. Call `UseComponents()` on the builder.
3. Build the site.
///
```

The body is an ordinary numbered list, so each step can hold paragraphs, code and images. The numbers sit in circles joined by a line.

## File Tree

```markdown
/// file-tree
- src/
  - **Program.cs** the entry point
  - Services/
    - Api.cs
  - ...
- README.md
///
```

- **Folders:** an entry with indented entries under it, or a name ending in `/`, is a folder. Folders with entries can be collapsed.
- **Names:** the name runs to the first space. Wrap it in `**` to highlight it.
- **Notes:** text after the name is shown beside it, dimmed.
- **Placeholders:** `...` or `…` stands for entries left out.

## Gallery

```markdown
/// gallery | 3
- ![Front three-quarter view](images/front.webp "Parked at the lookout")
- ![The cabin](images/cabin.webp)
///
```

The body is a list of Markdown images, laid out as a grid. `gallery` takes an optional column hint of `2`, `3` or `4`. Because the images stay Markdown, the Images plugin still adds their sizes and lazy loading, a title still becomes a caption, and the Lightbox plugin still lets readers open them full size.

## Specs

```markdown
/// specs | At a glance
- Price: $55,990
- Power: 165 kW
- 0-100 km/h: 7.4 s
- Range:
///
```

The argument is the panel title and each `Key: value` item becomes one row. An item with no value is left out, and a panel with no values is not written at all, so a page template can list every key and fill in only what it knows.

## Verdict

```markdown
/// verdict | Would we buy it?
    rating: 4.5/5
    pros:
      - Quiet, comfortable cabin
      - Real-world range close to the claim
    cons:
      - Firm ride on rough roads
Yes, as a second car for a household that can charge at home.
///
```

| Verdict option | Meaning |
|---|---|
| `rating` | A score such as `4.5/5`, `8/10` or `4`. The scale defaults to 5 and can be up to 10. It is drawn as stars, with half stars, and read out as "Rated 4.5 out of 5". |
| `pros` and `cons` | Lists shown side by side. |
| `pros-title` and `cons-title` | Change the "Pros" and "Cons" headings. |

The body is the summary, in Markdown. A verdict with no rating, summary, pros or cons is not written at all.

## Safety

Text is HTML-escaped. Attribute names may hold only letters, digits, `-`, `_` and `:`, and event-handler attributes such as `onclick` are dropped, so page text cannot add script.
