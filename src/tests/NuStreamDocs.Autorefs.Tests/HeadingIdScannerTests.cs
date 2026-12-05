// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.Autorefs.Tests;

/// <summary>Behavior tests for <c>HeadingIdScanner</c>.</summary>
public class HeadingIdScannerTests
{
    /// <summary>Gets the page URL used in scanner edge cases.</summary>
    private static ReadOnlySpan<byte> PageUrl => "page.html"u8;

    /// <summary>Each heading-with-id contributes one entry to the registry.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExtractsEveryHeadingId()
    {
        const int ExpectedCount = 2;
        AutorefsRegistry registry = new();
        var html = "<h1 id=\"intro\">Intro</h1>\n<p>body</p>\n<h2 id=\"detail\">Detail</h2>\n<h3>NoId</h3>"u8;
        HeadingIdScanner.ScanAndRegister(html, [.. "guide/intro.html"u8], registry);

        await Assert.That(registry.Count).IsEqualTo(ExpectedCount);
        await Assert.That(registry.TryResolve("intro"u8, out var introUrl)).IsTrue();
        await Assert.That(introUrl.AsSpan().SequenceEqual("guide/intro.html#intro"u8)).IsTrue();
        await Assert.That(registry.TryResolve("detail"u8, out var detailUrl)).IsTrue();
        await Assert.That(detailUrl.AsSpan().SequenceEqual("guide/intro.html#detail"u8)).IsTrue();
    }

    /// <summary>Empty <c>&lt;a id="..."&gt;</c> anchors — the form the <c>[](){#id}</c> markdown shorthand expands to — also register.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExtractsEmptyAnchorIds()
    {
        const int ExpectedCount = 2;
        AutorefsRegistry registry = new();
        var html = "<p>before</p><a href=\"\" id=\"T:Akavache.IFoo\"></a>\n<h1 id=\"intro\">Intro</h1>"u8;
        HeadingIdScanner.ScanAndRegister(html, [.. "api/foo.html"u8], registry);

        await Assert.That(registry.Count).IsEqualTo(ExpectedCount);
        await Assert.That(registry.TryResolve("T:Akavache.IFoo"u8, out var anchorUrl)).IsTrue();
        await Assert.That(anchorUrl.AsSpan().SequenceEqual("api/foo.html#T:Akavache.IFoo"u8)).IsTrue();
    }

    /// <summary>An anchor without an <c>id</c> attribute, and unrelated tags whose name starts with <c>a</c>, do not register.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IgnoresAnchorWithoutIdAndOtherATags()
    {
        AutorefsRegistry registry = new();
        var html = "<a href=\"x\">link</a><abbr id=\"nope\">abbr</abbr><article id=\"alsoNope\">x</article>"u8;
        HeadingIdScanner.ScanAndRegister(html, [.. "p.html"u8], registry);
        await Assert.That(registry.Count).IsEqualTo(0);
    }

    /// <summary>HTML without any heading IDs leaves the registry untouched.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SkipsHeadingsWithoutId()
    {
        AutorefsRegistry registry = new();
        HeadingIdScanner.ScanAndRegister("<p>just a paragraph</p>"u8, [.. PageUrl], registry);
        await Assert.That(registry.Count).IsEqualTo(0);
    }

    /// <summary>Only real heading and anchor elements publish targets, regardless of tag-name case.</summary>
    /// <returns>The registration assertions.</returns>
    [Test]
    public async Task RegistersRealElementsButNotExamplesInsideMarkup()
    {
        const int ExpectedTargets = 2;
        var registry = new AutorefsRegistry();
        var html = """
            <!-- <h2 id=comment> -->
            <p title="<a id=attribute>"></p>
            <script>const demo = "<a id=script>";</script>
            <textarea><h1 id=textarea></textarea>
            <A id=real-anchor></A><H3 id=real-heading>Heading</H3>
            """u8;

        HeadingIdScanner.ScanAndRegister(html, [.. PageUrl], registry);

        await Assert.That(registry.Count).IsEqualTo(ExpectedTargets);
        await Assert.That(registry.TryResolve("real-anchor"u8, out _)).IsTrue();
        await Assert.That(registry.TryResolve("real-heading"u8, out _)).IsTrue();
    }

    /// <summary>Tag-name lookalikes and trailing truncated tags cannot register bogus IDs.</summary>
    /// <param name="trailer">HTML after the valid anchor.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<a")]
    [Arguments("<a id=\"truncated\"")]
    [Arguments("<article id=\"unrelated\"></article>")]
    public async Task MalformedAnchor_PreservesOnlyKnownIds(string trailer)
    {
        const int KnownAnchorCount = 3;
        var registry = new AutorefsRegistry();
        var html = Encoding.UTF8.GetBytes($"<a>plain</a><a/><a\tid=\"known\"></a><a\rid=\"cr\"></a><a\nid=\"lf\"></a>{trailer}");

        HeadingIdScanner.ScanAndRegister(html, [.. PageUrl], registry);

        await Assert.That(registry.Count).IsEqualTo(KnownAnchorCount);
        await Assert.That(registry.TryResolve("known"u8, out _)).IsTrue();
        await Assert.That(registry.TryResolve("cr"u8, out _)).IsTrue();
        await Assert.That(registry.TryResolve("lf"u8, out _)).IsTrue();
    }

    /// <summary>A heading opener ending at the final byte still has a usable ID.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LastHeadingAtEndOfInput_RegistersItsId()
    {
        var registry = new AutorefsRegistry();

        HeadingIdScanner.ScanAndRegister("<h1 id=\"last\">"u8, [.. PageUrl], registry);

        await Assert.That(registry.TryResolve("last"u8, out _)).IsTrue();
    }

    /// <summary>The scanner requires a URL before publishing heading IDs.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyPageUrl_IsRejected() =>
        await Assert.That(static () => HeadingIdScanner.ScanAndRegister("<h1 id=\"first\">"u8, [], new())).Throws<ArgumentException>();

    /// <summary>Anchor tags without usable IDs do not publish a target when the page must be read in full.</summary>
    /// <returns>The registration assertions.</returns>
    [Test]
    public async Task IgnoresBareAndSelfClosingAnchorsBesideARealTarget()
    {
        var registry = new AutorefsRegistry();
        var html = "<!-- authored markup --><a></a><A/><a id=''></a><abbr id=other></abbr><h2 id=real>word</h2>"u8;
        HeadingIdScanner.ScanAndRegister(html, [.. PageUrl], registry);
        await Assert.That(registry.Count).IsEqualTo(1);
        await Assert.That(registry.TryResolve("real"u8, out _)).IsTrue();
    }
}
