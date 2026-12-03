// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.ReadingTime.Tests;

/// <summary>Behavior tests for <c>ReadingTimePlugin</c> and its word counter.</summary>
public class ReadingTimePluginTests
{
    /// <summary>Initial output capacity.</summary>
    private const int InitialOutputCapacity = 256;

    /// <summary>Words in the long fixture.</summary>
    private const int LongWordCount = 450;

    /// <summary>Words in the frontmatter fixture body.</summary>
    private const int FixtureWordCount = 5;

    /// <summary>Expected minutes for the long fixture at the default rate.</summary>
    private const int LongMinutes = 3;

    /// <summary>Gets a one-heading page.</summary>
    private static ReadOnlySpan<byte> HeadingHtml => "<h1>T</h1>"u8;

    /// <summary>Plugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() =>
        await Assert.That(new ReadingTimePlugin().Name.SequenceEqual("reading-time"u8)).IsTrue();

    /// <summary>Frontmatter and fenced code are not counted.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CounterSkipsFrontmatterAndFences()
    {
        var source = "---\ntitle: One two three\n---\n# Hello world\n\n```cs\nvar a = b;\n```\n\nThree more words.\n"u8;
        await Assert.That(WordCounter.Count(source)).IsEqualTo(FixtureWordCount);
    }

    /// <summary>Punctuation-only tokens are not words.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CounterIgnoresPunctuationTokens() =>
        await Assert.That(WordCounter.Count("a - b *** c"u8)).IsEqualTo(LongMinutes);

    /// <summary>Short pages round up to one minute and the block follows the H1.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InsertsAfterHeading()
    {
        var html = Run(new(), "# Hi\n\nfew words"u8, "<h1>Hi</h1><p>few words</p>"u8);
        await Assert.That(html).IsEqualTo(
            "<h1>Hi</h1><p class=\"nd-reading-time\"><time datetime=\"PT1M\">1 min read</time></p><p>few words</p>");
    }

    /// <summary>Pages without an H1 get the block at the start.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InsertsAtStartWithoutHeading()
    {
        var html = Run(new(), "text"u8, "<p>text</p>"u8);
        await Assert.That(html).StartsWith("<p class=\"nd-reading-time\">");
    }

    /// <summary>Longer pages use the words-per-minute rate.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EstimateUsesRate()
    {
        var source = Encoding.UTF8.GetBytes(string.Join(' ', Enumerable.Repeat("word", LongWordCount)));
        var html = Run(new(), source, HeadingHtml);
        await Assert.That(html).Contains("PT3M\">3 min read");
    }

    /// <summary>Options change the rate and label.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OptionsChangeRateAndLabel()
    {
        var source = Encoding.UTF8.GetBytes(string.Join(' ', Enumerable.Repeat("word", LongWordCount)));
        ReadingTimePlugin plugin = new(new(LongWordCount, [.. "minutes"u8]));
        var html = Run(plugin, source, HeadingHtml);
        await Assert.That(html).Contains("PT1M\">1 minutes");
    }

    /// <summary>Frontmatter number overrides the estimate.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FrontmatterOverrides()
    {
        var html = Run(new(), "---\nreading_time: 12\n---\n# T\n"u8, HeadingHtml);
        await Assert.That(html).Contains("PT12M\">12 min read");
    }

    /// <summary>Frontmatter false hides the block.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FrontmatterFalseHides()
    {
        var html = Run(new(), "---\nreading_time: false\n---\n# T\n"u8, HeadingHtml);
        await Assert.That(html).IsEqualTo(Encoding.UTF8.GetString(HeadingHtml));
    }

    /// <summary>UseReadingTime registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseReadingTimeRegisters()
    {
        await Assert.That(new DocBuilder().UseReadingTime()).IsTypeOf<DocBuilder>();
        await Assert.That(new DocBuilder().UseReadingTime(ReadingTimeOptions.Default)).IsTypeOf<DocBuilder>();
    }

    /// <summary>Drives one PostRender call.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="source">Markdown source.</param>
    /// <param name="html">Rendered HTML.</param>
    /// <returns>Output HTML.</returns>
    private static string Run(ReadingTimePlugin plugin, ReadOnlySpan<byte> source, ReadOnlySpan<byte> html)
    {
        ArrayBufferWriter<byte> output = new(InitialOutputCapacity);
        PagePostRenderContext ctx = new("p.md", source, html, output);
        plugin.PostRender(in ctx);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
