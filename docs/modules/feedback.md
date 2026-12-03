# Page Feedback (`NuStreamDocs.Feedback`)

**Package**: `NuStreamDocs.Feedback`

## What It Does

Adds a "Was this page helpful?" question with a Yes and a No button to the end of every page. When a reader clicks one, the answer is sent to the analytics service the page already uses. The buttons then switch off and a thank-you message appears.

The styles use the Material 3 theme's color tokens, with plain fallbacks for other themes. The script starts again after each instant-navigation page change, so the widget works on pages loaded without a full reload.

## Installation

```bash
dotnet add package NuStreamDocs.Feedback
```

```csharp
using NuStreamDocs.Feedback;

builder.UseFeedback();
```

## Analytics Support

The script sends the answer to every one of these services that is present on the page. Add one of them with `NuStreamDocs.Analytics` (see [Analytics](analytics.md)).

| Service | Call made |
| --- | --- |
| Google Analytics 4 | `gtag('event', 'feedback', { event_category, page, data })`, where `data` is `1` for helpful and `0` for not helpful |
| Plausible | `plausible('Feedback', { props: { page, helpful } })` |
| Umami | `umami.track('feedback', { page, helpful })` |
| Fathom | `fathom.trackEvent('feedback: helpful')` or `fathom.trackEvent('feedback: not helpful')` |

`helpful` is `yes` or `no`, and `page` is the page path. With no analytics on the page, the widget still thanks the reader but records nothing. Plausible may need the custom event named `Feedback` set up as a goal.

## Options

Pass a `FeedbackOptions` to change the text. Every value is UTF-8 bytes.

```csharp
builder.UseFeedback(FeedbackOptions.Default with
{
    Title = [.. "Did this answer your question?"u8],
    HelpfulLabel = [.. "Yes"u8],
    NotHelpfulLabel = [.. "No"u8],
    ThankYouText = [.. "Thanks, we read every answer."u8],
    NotHelpfulLinkTemplate =
        [.. "https://github.com/example/docs/issues/new?title={title}&body={url}"u8],
    NotHelpfulLinkText = [.. "Open an issue about this page"u8],
});
```

| Option | Default | Meaning |
| --- | --- | --- |
| `Title` | `Was this page helpful?` | Question above the buttons. |
| `HelpfulLabel` | `Yes` | Text of the positive button. |
| `NotHelpfulLabel` | `No` | Text of the negative button. |
| `ThankYouText` | `Thanks for your feedback!` | Message shown after either answer. |
| `NotHelpfulLinkTemplate` | empty | Link shown after a negative answer. Empty shows no link. |
| `NotHelpfulLinkText` | `Tell us how to improve this page` | Text of that link. |

In `NotHelpfulLinkTemplate`, `{title}` becomes the URL-encoded page title and `{url}` the URL-encoded page address. The link only appears when the result starts with `http://`, `https://` or `/`.

The button text is the button's accessible name. The thank-you message is announced to screen readers.

## Turning It Off Per Page

Add `feedback: false` to a page's frontmatter:

```yaml
---
feedback: false
---
```

## With Other Plugins

- **Content Security Policy.** The widget loads its script and stylesheet from your own site, so `NuStreamDocs.Csp` needs no extra source for it.
