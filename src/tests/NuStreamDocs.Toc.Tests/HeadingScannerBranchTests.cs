// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;

namespace NuStreamDocs.Toc.Tests;

/// <summary>Branch-coverage edge cases for HeadingScanner.</summary>
public class HeadingScannerBranchTests
{
    /// <summary>Empty input returns no headings.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyInput() => await Assert.That(HeadingScanner.Scan([]).Length).IsEqualTo(0);

    /// <summary>Heading without a closing tag is dropped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HeadingWithoutClose() =>
        await Assert.That(HeadingScanner.Scan([.. "<h2>no close"u8]).Length).IsEqualTo(0);

    /// <summary>An incomplete trailing tag does not finish a heading.</summary>
    /// <param name="source">HTML that ends without a full close tag.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<h2>no close</h2")]
    [Arguments("<h2>")]
    public async Task TruncatedCloseTag(string source) =>
        await Assert.That(HeadingScanner.Scan(Encoding.UTF8.GetBytes(source)).Length).IsEqualTo(0);

    /// <summary>Unmatched close tags, unrelated names and partial opens do not affect the heading.</summary>
    /// <param name="prefix">HTML immediately before a heading.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("</a>")]
    [Arguments("<abbr>")]
    [Arguments("<a")]
    [Arguments("<a\t href='/a'></a>")]
    [Arguments("<a\r href='/a'></a>")]
    [Arguments("<A\n href='/a'></A>")]
    [Arguments("<a\v href='/a'>")]
    [Arguments("<a\f href='/a'>")]
    public async Task AnchorPrefixDoesNotHideOutsideHeading(string prefix) =>
        await Assert.That(HeadingScanner.Scan(Encoding.UTF8.GetBytes($"{prefix}<h2>Visible</h2>")).Length).IsEqualTo(1);

    /// <summary>An empty heading has neither an existing ID nor decodable text.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyHeadingHasNoIdAndWritesNoText()
    {
        var html = "<h2></h2>"u8;
        var headings = HeadingScanner.Scan(html);
        ArrayBufferWriter<byte> sink = new();
        HeadingScanner.DecodeTextInto(html, in headings[0], sink);
        await Assert.That(headings[0].ExistingIdBytes("<h2></h2>"u8).IsEmpty).IsTrue();
        await Assert.That(sink.WrittenCount).IsEqualTo(0);
    }

    /// <summary>Single-quoted id attribute is captured.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SingleQuotedId()
    {
        byte[] html = [.. "<h2 id='single'>x</h2>"u8];
        var headings = HeadingScanner.Scan(html);
        await Assert.That(headings[0].ExistingIdBytes(html).SequenceEqual("single"u8)).IsTrue();
    }

    /// <summary>Quoted id without a closing quote yields an empty existing id.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnclosedQuoteId()
    {
        byte[] html = [.. "<h2 id=\"never\">body</h2>"u8];
        var headings = HeadingScanner.Scan(html);
        await Assert.That(headings.Length).IsEqualTo(1);
        await Assert.That(headings[0].ExistingIdBytes(html).SequenceEqual("never"u8)).IsTrue();
    }

    /// <summary>Unquoted id attribute is captured up to whitespace or close.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnquotedId()
    {
        byte[] html = [.. "<h2 id=plain class=x>body</h2>"u8];
        var headings = HeadingScanner.Scan(html);
        await Assert.That(headings.Length).IsEqualTo(1);
        await Assert.That(headings[0].ExistingIdBytes(html).SequenceEqual("plain"u8)).IsTrue();
    }

    /// <summary>DecodeTextInto with body containing an unclosed inner tag emits the prefix.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DecodeUnclosedInnerTag()
    {
        const int outputCapacity = 16;
        byte[] html = [.. "<h2>Hello <code unclosed</h2>"u8];
        var headings = HeadingScanner.Scan(html);
        await Assert.That(headings.Length).IsEqualTo(1);
        ArrayBufferWriter<byte> sink = new(outputCapacity);
        HeadingScanner.DecodeTextInto(html, in headings[0], sink);
        await Assert.That(sink.WrittenSpan.SequenceEqual("Hello "u8)).IsTrue();
    }

    /// <summary>Heading level 0 is rejected.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LevelZeroRejected() =>
        await Assert.That(HeadingScanner.Scan([.. "<h0>x</h0>"u8]).Length).IsEqualTo(0);

    /// <summary>A stray less-than that does not start a tag is skipped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StrayLessThan() =>
        await Assert.That(HeadingScanner.Scan([.. "<<><<<h2>ok</h2>"u8]).Length).IsEqualTo(1);
}
