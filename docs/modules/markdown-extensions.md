# Markdown Extensions

**Package**: `NuStreamDocs.MarkdownExtensions`

## What It Does

`NuStreamDocs.MarkdownExtensions` implements the block and inline Markdown extensions popularized by `pymdown-extensions` and `mkdocs-material`, all in single-pass UTF-8 without regular expressions.

## Enable Everything or Pick Individual Extensions

```csharp
using NuStreamDocs.MarkdownExtensions;

// Enable the full standard bundle:
builder.UseCommonMarkdownExtensions();

// Or enable individual extensions à la carte:
builder
    .UseAdmonitions()
    .UseTabs()
    .UseDetails()
    .UseFootnotes()
    .UseDefinitionLists()
    .UseAbbreviations()
    .UseAttrList()
    .UseTables()
    .UseCheckLists()
    .UseMark()
    .UseCaretTilde()
    .UseCriticMarkup()
    .UseInlineHilite()
    .UseMarkdownInHtml();
```

## Syntax Quick Reference

### Admonitions, GitHub Alerts & Collapsible Details

```markdown
!!! note "Important Configuration"
    Indented body content rendered inside a styled callout box.

> [!WARNING]
> GitHub blockquote alerts (`[!NOTE]`, `[!TIP]`, `[!IMPORTANT]`, `[!WARNING]`, `[!CAUTION]`) render as styled admonitions automatically.

??? warning "Click to expand"
    Collapsed `<details>` callout (`???+` starts expanded).
```

To disable GitHub blockquote alerts while keeping `!!! type` admonitions:

```csharp
builder.UseAdmonitions(static options => options with { GitHubAlerts = false });
```

### Content Tabs

```markdown
=== ".NET CLI"
    ```bash
    dotnet add package NuStreamDocs
    ```

=== "PackageReference"
    ```xml
    <PackageReference Include="NuStreamDocs" />
    ```
```

#### Linked tabs

Tab linking is off by default. Turn it on and every tab group on a page that has a tab with the
same label switches together. If a reader picks "Linux" in one group, all the other groups switch
to "Linux" too. The clicked tab stays where it is on screen, so the page does not jump.

```csharp
builder.UseTabs(static options => options with { LinkTabs = true });
```

- The reader's choice is saved in the browser (`localStorage`, key `nstd-tab-label`). It is applied
  on later page loads and after each soft navigation, so the choice follows the reader across the site.
- Groups that have no tab with the chosen label are left alone.
- Linking works by label text only. There is no group key, so every group that uses the same
  label is linked.
- The script (`assets/extensions/tabs-link.js`) is added only to pages that contain tabs. It loads
  with `defer` and uses no third-party library.
- Keyboard and screen reader behavior is unchanged. The tabs stay native radio buttons, and the
  script only sets which one is checked.
- Material for MkDocs has its own `content.tabs.link` feature. It only acts on the `[data-tabs]`
  markup that Material generates. NuStreamDocs tabs do not use that markup, so the theme script
  ignores them and the two do not conflict.

### Tables, Task Checklists, Footnotes & Abbreviations

```markdown
| Column | Alignment |
|:-------|----------:|
| Left   | Right     |

- [x] Completed item
- [ ] Pending item

Here is a statement with a footnote[^1] and TLS abbreviation.

[^1]: Footnote explanation rendered at the bottom of the page.
*[TLS]: Transport Layer Security
```

### Inline Formatting (`Mark`, `CaretTilde`, `CriticMarkup`, `AttrList`)

- `==highlighted text==` -> `<mark>highlighted text</mark>`
- `H~2~O` and `x^2^` -> `<sub>` and `<sup>`
- `{++added++}`, `{--deleted--}`, `{~~old~>new~~}` -> CriticMarkup `<ins>` / `<del>`
- `[Button](url){ .md-button .md-button--primary }` -> attaches classes/IDs/attributes
- `[570 million]{ data-stat="downloads" }` -> wraps only the bracketed text in a span. With `UseAttrList()`, the label can contain inline Markdown or appear inside emphasis: `**[570 *million*]{ data-stat="downloads" }**`. Links, reference links, and images keep their usual meaning.
