# Announcement Bar (`NuStreamDocs.Announcement`)

**Package**: `NuStreamDocs.Announcement`

## What It Does

An announcement bar is a strip at the very top of every page. Use it for a release, a survey or a migration notice. It works like the `announce` block in Material for MkDocs and the `banner` option in Astro Starlight.

- The bar is plain HTML in the page, so the page does not jump when it loads.
- Readers can dismiss it. Their choice is remembered in the browser, and a small inline script hides the bar before the page first paints.
- Any page can replace the bar, or hide it, from its frontmatter.
- It works with both the Material and Material 3 themes. The styles use the Material 3 color tokens, with fallbacks for the Material theme.

## Installation

```bash
dotnet add package NuStreamDocs.Announcement
```

```csharp
using NuStreamDocs.Announcement;

// A dismissible bar on every page.
builder.UseAnnouncement("release-2-2"u8, "NuStreamDocs 2.2 is out. [Read the notes](/blog/2-2/)"u8);
```

The first value is the bar's id. The second is the message.

## The Message

The message is inline Markdown: bold, italics, code and links work. Block elements such as lists and headings do not. The text comes from your own build configuration, so raw HTML in it is passed through as written.

## Dismissal

The id is the key the browser remembers a dismissal under, stored in `localStorage` as `nd-announce:<id>`. Change the id when you write a new message and everyone sees the bar again.

For full control, pass options:

```csharp
builder.UseAnnouncement(new AnnouncementOptions(
    Id: [.. "release-2-2"u8],
    Content: [.. "NuStreamDocs 2.2 is out."u8],
    Dismissible: false));
```

A bar that is not dismissible has no close button and no script, and needs no id.

## Per-Page Banners

Set `banner` in a page's frontmatter to show a different bar on that page:

```yaml
---
banner: "This page covers the **beta** API."
---
```

Set `banner: false` to hide the site-wide bar on a page.

A page banner is inline Markdown too. It is never dismissible, so it does not touch `localStorage`. Only a one-line value is read.

To use page banners without a site-wide bar, call `builder.UseAnnouncement()`.

## Accessibility

- The bar is a `role="region"` with the label "Announcement".
- Dismissal is a real `<button>` with the accessible name "Dismiss announcement".
- The close button shows a focus ring for keyboard users.

## How It Fits In

The plugin runs right after the theme has built the page, and puts the bar straight after the opening `<body>` tag. No theme template change is needed. It runs before the CSP plugin, so `NuStreamDocs.Csp` hashes the dismissal script into the policy.

The stylesheet is `assets/extensions/announcement.css`. Pages with no bar do not link it.
