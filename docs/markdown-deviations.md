# Markdown Support and Documented Deviations

NuStreamDocs renders Markdown to HTML in a single UTF-8 pass. The core renderer and optional extensions aim to support both GitHub Flavored Markdown (CommonMark / GFM) and MkDocs-style Markdown syntax, staying compliant with both standards wherever they agree.

When CommonMark/GFM and MkDocs (Python-Markdown) disagree, or when strict performance and HTML5 validity require a deliberate choice, NuStreamDocs follows the rules documented below.

## Core CommonMark and GFM Behavior

### Lists

- **Marker-column indentation.** A list item's body aligns with the item's content column rather than requiring a fixed four-space indent. Two spaces after `- ` and three spaces after `1. ` nest child lists and blocks cleanly.

```markdown
- parent one
  - child one
  - child two
- parent two
```

```html
<ul>
<li>parent one
<ul>
<li>child one</li>
<li>child two</li>
</ul>
</li>
<li>parent two</li>
</ul>
```

- **Lists interrupt paragraphs.** A list can start directly after a paragraph line without an intervening blank line.
- **Ordered list start numbers.** `5.` emits `<ol start="5">`, and `0.` emits `<ol start="0">`. Both `1.` and `1)` start ordered lists.
- **Marker changes start a new list.** Switching between bullet and ordered markers (or distinct marker types) closes the current list and opens a new one.
- **List-wide loose vs. tight mode.** If any two items in a list are separated by a blank line, the whole list is loose and every item wraps its blocks in `<p>`.
- **Empty list items.** A line containing only `-`, `*`, `+`, or `1.` renders an empty `<li></li>` rather than turning the preceding line into a setext heading.
- **Sibling items after nested lists.** A sibling item after a nested list and a blank line stays a sibling of the parent item.

### Headings

- **ATX headings require a space.** `#hashtag` remains plain text. ATX headings take one to six `#` characters (`####### text` is a paragraph) and may be indented by up to three spaces.
- **Closing `#` runs.** A trailing `#` sequence preceded by a space (even when followed by trailing spaces, such as `# text # `) is stripped from the heading text.
- **Setext headings.** Setext headings may span multiple paragraph lines above the `===` or `---` underline.

### Block Quotes and Raw HTML

- **Blank lines split block quotes.** Block quotes separated by an unquoted blank line render as separate `<blockquote>` elements. A lone `>` line renders an empty block quote without lazily pulling the next unquoted line into it.
- **HTML blocks end at a blank line.** Standard block-level HTML terminates at the next blank line, allowing Markdown blocks after the blank line to parse as Markdown. Inline angle-bracket expressions are raw HTML only when the tag name is a known HTML, SVG or MathML element, or a custom element (a name containing a hyphen), and the tag is valid CommonMark §6.6 syntax. Everything else, such as C# generic signatures (`List<T>`, `<TKey, TValue>`, `<T?>`) or `<Foo>`, is escaped as text, including inside link labels and headings. This deviates from CommonMark, which treats any tag name as raw HTML, so generated and hand-written API text renders as written.

### Code Blocks and Code Spans

- **Fenced code blocks.** Fences can interrupt paragraphs directly without producing invalid `<p><pre>` nesting. An unclosed fence runs to the end of the document and can only be closed by a fence using the same character (`~` or `` ` ``) of at least the opening length. An empty fence renders `<pre><code></code></pre>`.
- **Fence info metadata.** The first token after the opening fence sets `class="language-..."`. Any remaining text on the fence line is preserved in a `data-info` attribute on `<code>` for syntax highlighters and plugins:

````markdown
```js title="a.js" {1,3}
let a = 1;
```
````

```html
<pre><code class="language-js" data-info="title=&quot;a.js&quot; {1,3}">let a = 1;
</code></pre>
```

- **Tabs in code.** Leading indentation tabs expand to spaces; tabs inside fenced code content after leading indentation are preserved verbatim. A trailing tab on a paragraph line is not treated as a hard line break.
- **Exact backtick matching.** Code spans pair only backtick runs of equal length, including empty or whitespace-only spans. Unmatched backtick runs stay literal text.

### Inline Text, Emphasis, and Links

- **ASCII punctuation escapes.** Every ASCII punctuation character can be escaped with a leading backslash (`\`).
- **Plain `mailto:` autolinks.** Email autolinks (`<user@example.com>`) emit readable `mailto:` links without entity obfuscation.
- **CommonMark emphasis rules with bounded depth.** Emphasis and strong spans follow CommonMark delimiter-run pairing rules, keeping word-internal underscores literal. To bound stack and CPU cost on pathological inputs, emphasis nests up to 32 spans deep; markers beyond 32 levels stay literal.
- **Link nesting and destinations.** An inline link inside another inline link's label stays literal (`[a [l](m)](u)` links to `u` with text `a [l](m)`), while images, autolinks, and reference links inside link text resolve normally. Bare link destinations preserve attached quotes (`[a](http://example.com/"x")` keeps `"x"` in the URL rather than treating it as a title without whitespace).
- **Reference link definitions.** Consecutive reference definitions resolve independently, malformed definitions such as `[broken]: <unclosed` stay literal paragraph text without swallowing following lines, and collapsed or full references inside another reference link's label resolve consistently.

## Optional Extensions Beyond Core Markdown

Features from GitHub Flavored Markdown and MkDocs/PyMdown Extensions that go beyond core CommonMark blocks and inlines ship as opt-in plugins so builds pay only for the syntax they enable:

| Feature | Package / Builder Extension |
|---|---|
| Pipe tables, admonitions (`!!!`), collapsible details (`???`), content tabs (`===`), task lists, footnotes, definition lists, attribute lists (`{#id .class}`), abbreviations, CriticMarkup, `md_in_html` | `NuStreamDocs.MarkdownExtensions` (`.UseCommonMarkdownExtensions()`) |
| Bare URL and email autolinking | `NuStreamDocs.MagicLink` (`.UseMagicLink()`) |
| TeX math (`$x$`, `$$x$$`) and MathJax runtime | `NuStreamDocs.Arithmatex` (`.UseArithmatex()`), `NuStreamDocs.Arithmatex.MathJax` (`.UseMathJax()`) |
| `:shortcode:` emoji, `++ctrl+alt+del++` keyboard chords, smart typography | `NuStreamDocs.Emoji`, `NuStreamDocs.Keys`, `NuStreamDocs.SmartSymbols` |
| Heading permalinks and per-page table of contents | `NuStreamDocs.Toc` (`.UseToc()`) |
| Syntax highlighting, line numbers, diffs, callouts, custom fences | `NuStreamDocs.Highlight` (`.UseHighlight()`), `NuStreamDocs.SuperFences` (`.UseSuperFences()`) |

See the [README](../README.md) and [Documentation Hub](index.md) for the complete module list.
