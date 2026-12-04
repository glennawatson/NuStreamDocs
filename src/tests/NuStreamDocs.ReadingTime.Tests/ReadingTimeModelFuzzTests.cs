// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.ReadingTime.Tests;

/// <summary>Models word counting, minute choice, and insertion into rendered HTML.</summary>
public class ReadingTimeModelFuzzTests
{
    /// <summary>Reproducible seed.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Cases per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum generated document words or tokens.</summary>
    private const int MaximumTokens = 64;

    /// <summary>Maximum overridden reading speed.</summary>
    private const int MaximumRate = 32;

    /// <summary>Maximum explicit minute override.</summary>
    private const int MaximumMinutes = 90;

    /// <summary>Input tokens with independently classified word status.</summary>
    private static readonly (string Text, bool IsWord)[] Tokens =
    [
        ("Café", true), ("你好", true), ("re-open", true), ("30", true), ("word!", true),
        ("***", false), ("#", false), ("...", false)
    ];

    /// <summary>Frontmatter and fenced text do not contribute to a generated word count.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CountsProseButNotFencesOrPunctuation() =>
        Gen.Select(Gen.Int[0, Tokens.Length - 1].Array[0, MaximumTokens], Gen.Bool).Sample(
            VerifyWordCount,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Minute estimates round up, with a custom rate, explicit override, or hidden output.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EstimateAndOverrideFollowThePageModel() =>
        Gen.Select(Gen.Int[0, MaximumTokens], Gen.Int[0, MaximumRate], Gen.Int[0, MaximumMinutes], Gen.Bool).Sample(
            VerifyEstimate,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>An H1 in real markup, not a lookalike in a comment or attribute, determines insertion.</summary>
    /// <param name="rawElement">Element whose content is text rather than markup.</param>
    [Test]
    [Arguments("script")]
    [Arguments("style")]
    [Arguments("textarea")]
    [Arguments("title")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void HeadingInsertionUsesRealMarkup(string rawElement) =>
        Gen.Select(Gen.Int[1, MaximumMinutes], Gen.Bool, Gen.Bool).Sample(
            (minutes, heading, upperCase) => VerifyHeading(minutes, heading, upperCase, rawElement),
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>A missing or unfinished H1 falls back to an annotation before the whole fragment.</summary>
    /// <param name="html">Fragment without a complete H1.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("</h1><p>Body</p>")]
    [Arguments("<h1>Unfinished<")]
    [Arguments("<h1 title=\"Incomplete")]
    public async Task IncompleteHeadingsLeaveTheOriginalFragmentIntact(string html) =>
        await Assert.That(Render(new(), "one", html)).IsEqualTo($"{TimeBlock(1, "min read")}{html}");

    /// <summary>Builds generated Markdown and counts expected words independently of scanning.</summary>
    /// <param name="indices">Token choices.</param>
    /// <param name="tildeFence">Whether the ignored code uses tildes.</param>
    /// <returns>True when the generated word count matches the token model.</returns>
    private static bool VerifyWordCount(int[] indices, bool tildeFence)
    {
        var marker = tildeFence ? "~~~" : "\u0060\u0060\u0060";
        var source = new StringBuilder($"---\ntitle: Ignored metadata\n---\n{marker}\nignore these words\n{marker}\n");
        var expected = 0;
        foreach (var index in indices)
        {
            var (token, isWord) = Tokens[index];
            _ = source.Append(token).Append((index & 1) is 0 ? "\t" : "\r\n");
            expected += isWord ? 1 : 0;
        }

        return WordCounter.Count(Encoding.UTF8.GetBytes(source.ToString())) == expected;
    }

    /// <summary>Checks the estimate, explicit minutes or opt-out using the public rendering hook.</summary>
    /// <param name="words">Number of prose words.</param>
    /// <param name="rate">Configured word count per minute, or zero to exercise the default.</param>
    /// <param name="minutes">Explicit minutes, or zero to use the estimate.</param>
    /// <param name="hidden">Whether the output is hidden.</param>
    /// <returns>True when the HTML matches the generated settings.</returns>
    private static bool VerifyEstimate(int words, int rate, int minutes, bool hidden)
    {
        const string html = "<h1>Guide</h1><p>Body</p>";
        var minutesOption = minutes.ToString(CultureInfo.InvariantCulture);
        var prose = new StringBuilder($"---\nreading_time: {(hidden ? "false" : minutesOption)}\n---\n");
        for (var i = 0; i < words; i++)
        {
            _ = prose.Append("café ");
        }

        ReadingTimePlugin plugin = new(new(rate, [.. "min & review"u8]));
        var useRate = rate is 0 ? ReadingTimeOptions.DefaultWordsPerMinute : rate;
        var estimated = Math.Max(1, (int)Math.Ceiling((double)words / useRate));
        var displayed = minutes is 0 ? estimated : minutes;
        var expected = hidden ? html : $"<h1>Guide</h1>{TimeBlock(displayed, "min &amp; review")}<p>Body</p>";
        return Render(plugin, prose.ToString(), html) == expected;
    }

    /// <summary>Models placement when fake headings appear before a real heading or no heading exists.</summary>
    /// <param name="minutes">Explicit minute value.</param>
    /// <param name="heading">Whether the document has a real H1.</param>
    /// <param name="upperCase">Whether the real heading uses uppercase spelling.</param>
    /// <param name="rawElement">Element whose content is text rather than markup.</param>
    /// <returns>True when the annotation follows the real H1, or is prepended when there is none.</returns>
    private static bool VerifyHeading(int minutes, bool heading, bool upperCase, string rawElement)
    {
        var prefix = $"""<!-- <h1>comment</h1> --><{rawElement}>example '<h1>example</h1>';</{rawElement}><p title="example </h1>">Intro</p>""";
        const string body = "<p>Body</p>";
        var h1 = upperCase ? "<H1>Guide</H1>" : "<h1>Guide</h1>";
        var html = heading ? $"{prefix}{h1}{body}" : $"{prefix}{body}";
        var block = TimeBlock(minutes, "min read");
        var expected = heading ? $"{prefix}{h1}{block}{body}" : $"{block}{prefix}{body}";
        var source = string.Create(CultureInfo.InvariantCulture, $"---\nreading_time: {minutes}\n---\n");
        return Render(new(), source, html) == expected;
    }

    /// <summary>Assembles the expected reading-time paragraph.</summary>
    /// <param name="minutes">Minutes shown.</param>
    /// <param name="label">Already-escaped label.</param>
    /// <returns>Expected HTML.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string TimeBlock(int minutes, string label) =>
        string.Create(CultureInfo.InvariantCulture, $"<p class=\"nd-reading-time\"><time datetime=\"PT{minutes}M\">{minutes} {label}</time></p>");

    /// <summary>Runs the reading-time post-render hook.</summary>
    /// <param name="plugin">Configured plugin.</param>
    /// <param name="source">Original Markdown.</param>
    /// <param name="html">Rendered HTML.</param>
    /// <returns>Annotated HTML.</returns>
    private static string Render(ReadingTimePlugin plugin, string source, string html)
    {
        ArrayBufferWriter<byte> sink = new();
        PagePostRenderContext context = new("guide.md", Encoding.UTF8.GetBytes(source), Encoding.UTF8.GetBytes(html), sink);
        plugin.PostRender(in context);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
