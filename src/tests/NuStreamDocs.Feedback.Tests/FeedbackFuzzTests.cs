// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Feedback.Tests;

/// <summary>Checks frontmatter, localized text and URL template options across generated pages.</summary>
public class FeedbackFuzzTests
{
    /// <summary>Number of generated cases per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum length of the generated text tokens.</summary>
    private const int WordLength = 24;

    /// <summary>Fixed seed for matching cases across target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>A site's text remains data in the intended text or attribute context after rendering.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WidgetOptionsAreEscapedByContext() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, WordLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (word, link) = sample;
                    var options = new FeedbackOptions(
                        Encoding.UTF8.GetBytes($"¿{word} < useful?"),
                        Encoding.UTF8.GetBytes($"Sí & {word}"),
                        Encoding.UTF8.GetBytes($"No > \"{word}\""),
                        Encoding.UTF8.GetBytes($"Merci \"{word}\" & gracias"),
                        link ? Encoding.UTF8.GetBytes($"/feedback/{word}?page={{url}}&title={{title}}") : [],
                        Encoding.UTF8.GetBytes($"Écrire \"{word}\" & partager"));
                    var html = $"<article><p>{word}</p></article>";
                    var updated = Render(options, $"# {word}", html);
                    return updated.StartsWith($"{html}\n<aside", StringComparison.Ordinal)
                        && updated.Contains($"nd-feedback__title\">¿{word} &lt; useful?</p>", StringComparison.Ordinal)
                        && updated.Contains($"data-nd-feedback-value=\"1\">Sí &amp; {word}</button>", StringComparison.Ordinal)
                        && updated.Contains($"data-nd-feedback-value=\"0\">No &gt; \"{word}\"</button>", StringComparison.Ordinal)
                        && updated.Contains($"data-thanks=\"Merci &quot;{word}&quot; &amp; gracias\"", StringComparison.Ordinal)
                        && CheckLink(updated, word, link);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Only the supported false values in the page frontmatter disable the widget.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void FrontmatterOptOutDoesNotAlterArticle() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, WordLength], Gen.OneOf("false", "False", "true"), Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (word, value, isFlag, windowsLines) = sample;
                    var key = isFlag ? "feedback" : "other";
                    var newline = windowsLines ? "\r\n" : "\n";
                    var source = $"---{newline}title: {word}{newline}{key}: {value}{newline}---{newline}# {word}{newline}feedback: false";
                    var html = $"<article><p>{word}</p></article>";
                    var output = Render(FeedbackOptions.Default, source, html);
                    var hidden = isFlag && value is "false" or "False";
                    return hidden
                        ? output == html
                        : output.StartsWith($"{html}\n<aside", StringComparison.Ordinal);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Checks that link template placeholders and escaping survive until browser substitution.</summary>
    /// <param name="output">The rendered feedback markup.</param>
    /// <param name="word">The token in the generated link.</param>
    /// <param name="link">Whether a link was configured.</param>
    /// <returns>True when both link attributes are present and escaped, or when neither is present.</returns>
    private static bool CheckLink(string output, string word, bool link) =>
        link
            ? output.Contains($"data-link-template=\"/feedback/{word}?page={{url}}&amp;title={{title}}\"", StringComparison.Ordinal)
                && output.Contains($"data-link-text=\"Écrire &quot;{word}&quot; &amp; partager\"", StringComparison.Ordinal)
            : !output.Contains("data-link-template", StringComparison.Ordinal)
                && !output.Contains("data-link-text", StringComparison.Ordinal);

    /// <summary>Runs the post-render hook on the generated Markdown and HTML.</summary>
    /// <param name="options">The widget options.</param>
    /// <param name="source">The page's Markdown source.</param>
    /// <param name="html">The unmodified article HTML.</param>
    /// <returns>The output HTML.</returns>
    private static string Render(FeedbackOptions options, string source, string html)
    {
        var output = new ArrayBufferWriter<byte>();
        var context = new PagePostRenderContext("feedback.md", Encoding.UTF8.GetBytes(source), Encoding.UTF8.GetBytes(html), output);
        new FeedbackPlugin(options).PostRender(in context);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
