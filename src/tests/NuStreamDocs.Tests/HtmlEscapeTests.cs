// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Html;

namespace NuStreamDocs.Tests;

/// <summary>Direct unit tests for the byte-level HtmlEscape helpers.</summary>
public class HtmlEscapeTests
{
    /// <summary>Number of escaped-text runs checked by the model.</summary>
    private const int EscapeSamples = 256;

    /// <summary>EscapeText replaces every text-content escapable byte.</summary>
    /// <param name="source">Raw UTF-8 input.</param>
    /// <param name="expected">Expected escaped UTF-8 output.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("plain", "plain")]
    [Arguments("a & b", "a &amp; b")]
    [Arguments("a < b > c", "a &lt; b &gt; c")]
    [Arguments("say \"hi\"", "say &quot;hi&quot;")]
    [Arguments("&<>\"", "&amp;&lt;&gt;&quot;")]
    [Arguments("&&&&", "&amp;&amp;&amp;&amp;")]
    [Arguments("x &&amp; &&quot; y", "x &amp;&amp; &amp;&quot; y")]
    [Arguments("&# &#x &#X; &#65; &#X41;", "&amp;# &amp;#x &amp;#X; &#65; &#X41;")]
    [Arguments("&#", "&amp;#")]
    [Arguments("&frac12; &sup2; &sup2", "&frac12; &sup2; &amp;sup2")]
    [Arguments("", "")]
    public async Task EscapeTextByte(string source, string expected)
    {
        ArrayBufferWriter<byte> sink = new();
        HtmlEscape.EscapeText(Encoding.UTF8.GetBytes(source), sink);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo(expected);
    }

    /// <summary>Sizes the expanded run once while preserving existing entities and preceding output.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EscapeTextReservesTheExpandedRun()
    {
        const int InitialCapacity = 16;
        var source = "& &amp; &#X41; <> \" &bad"u8;
        var expected = "&amp; &amp; &#X41; &lt;&gt; &quot; &amp;bad"u8;
        var sink = new ArrayBufferWriter<byte>(InitialCapacity);
        sink.Write("prefix:"u8);

        HtmlEscape.EscapeText(source, sink);

        await Assert.That(sink.Capacity).IsEqualTo(InitialCapacity + expected.Length);
        await Assert.That(sink.WrittenSpan.SequenceEqual("prefix:&amp; &amp; &#X41; &lt;&gt; &quot; &amp;bad"u8)).IsTrue();
    }

    /// <summary>Falls back to streaming when the fully escaped output cannot fit a single reservation.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EscapeTextReservationRespectsCapacityLimit()
    {
        var source = "a & b"u8;
        var sink = new ArrayBufferWriter<byte>();
        HtmlEscape.EscapeLargeText(source, sink, source.Length);
        await Assert.That(sink.WrittenSpan.SequenceEqual("a &amp; b"u8)).IsTrue();
    }

    /// <summary>Contiguous and streaming paths emit the same bytes for mixed entities and raw input.</summary>
    /// <param name="cancellationToken">Cancellation for the generated examples.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EscapeTextWithAndWithoutReservation(CancellationToken cancellationToken)
    {
        const int MaximumParts = 64;
        const int MaximumExpansion = 6;
        byte[][] tokens =
        [
            [.. "é😀"u8], [.. "&amp; &#65; &#x41;"u8], [.. " &bogus &frac12;"u8], [.. "<>\"&"u8],
            [.. "&#x; &#;\r\n"u8], [0x00, 0xFF],
        ];
        Gen.Int[0, tokens.Length - 1].Array[1, MaximumParts].Sample(
            choices =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var source = new ArrayBufferWriter<byte>();
                for (var i = 0; i < choices.Length; i++)
                {
                    source.Write(tokens[choices[i]]);
                }

                var reserved = new ArrayBufferWriter<byte>();
                var streamed = new ForwardingByteWriter(new ArrayBufferWriter<byte>(source.WrittenCount * MaximumExpansion));
                HtmlEscape.EscapeText(source.WrittenSpan, reserved);
                HtmlEscape.EscapeText(source.WrittenSpan, streamed);
                return reserved.WrittenSpan.SequenceEqual(streamed.WrittenSpan);
            },
            seed: "0000007mYRGG",
            iter: EscapeSamples,
            threads: 1);
    }

    /// <summary>EscapeAttribute escapes only <c>&amp;</c> and <c>"</c>; leaves <c>&lt;</c>/<c>&gt;</c> literal.</summary>
    /// <param name="source">Raw UTF-8 input.</param>
    /// <param name="expected">Expected escaped UTF-8 output.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("plain", "plain")]
    [Arguments("a & b", "a &amp; b")]
    [Arguments("a < b > c", "a < b > c")]
    [Arguments("say \"hi\"", "say &quot;hi&quot;")]
    [Arguments("&<>\"", "&amp;<>&quot;")]
    [Arguments("", "")]
    public async Task EscapeAttribute(string source, string expected)
    {
        ArrayBufferWriter<byte> sink = new();
        HtmlEscape.EscapeAttribute(Encoding.UTF8.GetBytes(source), sink);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo(expected);
    }

    /// <summary>EscapeAttribute leaves multi-byte UTF-8 sequences untouched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EscapeAttributeMultiByteUntouched()
    {
        ArrayBufferWriter<byte> sink = new();
        HtmlEscape.EscapeAttribute("café \"日本語\""u8, sink);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo("café &quot;日本語&quot;");
    }

    /// <summary>EscapeText (UTF-16) writes the same bytes as the byte overload.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EscapeTextCharsMatchesBytes()
    {
        const string Source = "a & b < c > d \"e\"";
        ArrayBufferWriter<byte> charSink = new();
        HtmlEscape.EscapeText(Source.AsSpan(), charSink);
        ArrayBufferWriter<byte> byteSink = new();
        HtmlEscape.EscapeText("a & b < c > d \"e\""u8, byteSink);
        await Assert.That(charSink.WrittenSpan.SequenceEqual(byteSink.WrittenSpan)).IsTrue();
    }

    /// <summary>UTF-16 escaping writes only the supplied content, including Unicode immediately after an entity.</summary>
    /// <param name="source">UTF-16 text.</param>
    /// <param name="expected">Expected escaped text.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("", "")]
    [Arguments("é😀日本語", "é😀日本語")]
    [Arguments("<é😀", "&lt;é😀")]
    public async Task EscapeTextCharsPreservesUnescapedUnicodeRuns(string source, string expected)
    {
        ArrayBufferWriter<byte> sink = new();
        HtmlEscape.EscapeText(source.AsSpan(), sink);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo(expected);
    }
}
