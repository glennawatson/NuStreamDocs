# Reading Time

**Package**: `NuStreamDocs.ReadingTime`

Shows an estimated reading time, such as "8 min read", under each page's first heading.

```csharp
using NuStreamDocs.ReadingTime;

builder.UseReadingTime();
```

The plugin counts the words in the page's Markdown. It skips the frontmatter and fenced code blocks. It divides by 200 words per minute, rounds up, and never shows less than 1 minute.

The result is inserted straight after the first `</h1>`. If the page has no `<h1>`, it goes at the start of the article:

```html
<h1>My page</h1><p class="nd-reading-time"><time datetime="PT8M">8 min read</time></p>
```

## Options

Change the reading speed or the label with `ReadingTimeOptions`:

```csharp
builder.UseReadingTime(new ReadingTimeOptions(238, "min lesen"u8.ToArray()));
```

| Option | Default | Meaning |
| --- | --- | --- |
| `WordsPerMinute` | `200` | Reading speed. Values below 1 fall back to the default. |
| `Label` | `min read` | UTF-8 text shown after the number. |

## Frontmatter

| Key | Effect |
| --- | --- |
| `reading_time: 12` | Shows 12 minutes and skips the estimate. |
| `reading_time: false` | Hides the reading time on this page. |

## Styling

The paragraph has the class `nd-reading-time`. Style it in your own stylesheet, for example `.nd-reading-time { opacity: .7; }`.
