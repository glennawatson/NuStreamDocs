// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.Toc.Tests;

/// <summary>Parameterized inputs for HeadingScanner.Scan covering heading level, id quoting, and stop-byte branches.</summary>
public class HeadingScannerParameterizedTests
{
    /// <summary>Heading levels h1..h6 are all recognized.</summary>
    /// <param name="level">Heading level digit.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    [Arguments(4)]
    [Arguments(5)]
    [Arguments(6)]
    public async Task HeadingLevelRecognized(int level)
    {
        var html = Encoding.UTF8.GetBytes($"<h{level}>x</h{level}>");
        var headings = HeadingScanner.Scan(html);
        await Assert.That(headings.Length).IsEqualTo(1);
        await Assert.That(headings[0].Level).IsEqualTo(level);
    }

    /// <summary>Out-of-range level digits are rejected.</summary>
    /// <param name="level">Bogus level.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(0)]
    [Arguments(7)]
    [Arguments(9)]
    public async Task OutOfRangeLevelsIgnored(int level)
    {
        var html = Encoding.UTF8.GetBytes($"<h{level}>x</h{level}>");
        await Assert.That(HeadingScanner.Scan(html).Length).IsEqualTo(0);
    }

    /// <summary>Quoted id attribute styles all round-trip the value.</summary>
    /// <param name="quote">Quote character.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments('"')]
    [Arguments('\'')]
    public async Task QuotedIdRoundTrips(char quote)
    {
        var html = Encoding.UTF8.GetBytes($"<h2 id={quote}target{quote}>x</h2>");
        var headings = HeadingScanner.Scan(html);
        await Assert.That(headings[0].ExistingIdBytes(html).SequenceEqual("target"u8)).IsTrue();
    }

    /// <summary>Unquoted id stops at every recognized stop byte.</summary>
    /// <param name="trailing">Trailing whitespace/close character.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(' ')]
    [Arguments('\t')]
    [Arguments('>')]
    public async Task UnquotedIdStopBytes(char trailing)
    {
        var html = Encoding.UTF8.GetBytes($"<h2 id=plain{trailing}class=\"x\">body</h2>");
        var headings = HeadingScanner.Scan(html);
        await Assert.That(headings[0].ExistingIdBytes(html).SequenceEqual("plain"u8)).IsTrue();
    }

    /// <summary>Mixed-case <c>h</c> in the close tag still terminates the heading.</summary>
    /// <param name="openTag">Opener.</param>
    /// <param name="closeTag">Closer.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<h2>", "</h2>")]
    [Arguments("<H2>", "</H2>")]
    [Arguments("<h2>", "</H2>")]
    public async Task CaseInsensitiveCloseTag(string openTag, string closeTag)
    {
        var html = Encoding.UTF8.GetBytes($"{openTag}body{closeTag}");
        await Assert.That(HeadingScanner.Scan(html).Length).IsEqualTo(1);
    }

    /// <summary>Heading names must match exactly; whitespace before a real end bracket is preserved.</summary>
    /// <returns>The offset and text checks.</returns>
    [Test]
    public async Task EndTagNamesAndOffsetsSurviveLookalikes()
    {
        const int ExpectedHeadings = 2;
        var prefix = "<a><h2>Card</h2></A \t>"u8;
        var open = "<H3 id='section'>"u8;
        var inner = "One</header></h2></h30><em>Two</em>"u8;
        var close = "</H3 \t>"u8;
        byte[] html = [.. prefix, .. open, .. inner, .. close, .. "<h2>After</h2>"u8];
        var headings = HeadingScanner.Scan(html);
        var closeStart = prefix.Length + open.Length + inner.Length;
        var secondStart = closeStart + close.Length;
        var firstStart = prefix.Length;
        await Assert.That(headings.Length).IsEqualTo(ExpectedHeadings);
        await Assert.That(headings[0].OpenTagStart).IsEqualTo(firstStart);
        await Assert.That(headings[0].CloseTagStart).IsEqualTo(closeStart);
        await Assert.That(headings[1].OpenTagStart).IsEqualTo(secondStart);
    }

    /// <summary>A result spanning several buffer sizes retains every heading after the next scan.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LargeHeadingListsAreIndependentAndOrdered()
    {
        const int headingCount = 70;
        const int bytesPerHeading = 32;
        StringBuilder source = new(headingCount * bytesPerHeading);
        var expected = new string[headingCount];
        for (var i = 0; i < headingCount; i++)
        {
            var id = $"section-{i}";
            _ = source.Append("<h2 id=\"").Append(id).Append("\">Text</h2>");
            expected[i] = id;
        }

        var html = Encoding.UTF8.GetBytes(source.ToString());
        var headings = HeadingScanner.Scan(html);
        _ = source.Clear();
        for (var i = 0; i < headingCount; i++)
        {
            _ = source.Append("<h3>Replacement</h3>");
        }

        var next = HeadingScanner.Scan(Encoding.UTF8.GetBytes(source.ToString()));
        await Assert.That(next.Length).IsEqualTo(headingCount);
        await Assert.That(headings.Length).IsEqualTo(headingCount);

        var actual = Array.ConvertAll(headings, heading => Encoding.UTF8.GetString(heading.ExistingIdBytes(html)));
        await Assert.That(actual.AsSpan().SequenceEqual(expected)).IsTrue();
    }
}
