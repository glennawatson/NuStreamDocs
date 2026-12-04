// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.Toc.Tests;

/// <summary>Tests for <c>HeadingSlugifier</c>.</summary>
public class HeadingSlugifierTests
{
    /// <summary>Gets the slug used for headings with no usable text.</summary>
    private static ReadOnlySpan<byte> FallbackSlug => "section"u8;

    /// <summary>Assigning slugs to an empty set has no output or collisions.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NoHeadingsReturnNoSlugs()
    {
        var (slugged, collisions) = HeadingSlugifier.AssignSlugs("<p>Body</p>"u8, []);
        await Assert.That(slugged.Length).IsEqualTo(0);
        await Assert.That(collisions).IsEqualTo(0);
    }

    /// <summary>Long title processing handles both pooled output and the fallback slug.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LongTitlesPreserveOrDiscardText()
    {
        const int titleLength = 512;
        var title = new byte[titleLength];
        title.AsSpan().Fill((byte)'Q');
        var slug = HeadingSlugifier.SlugifyToBytes(title);
        title.AsSpan().Fill((byte)'q');
        await Assert.That(slug.AsSpan().SequenceEqual(title)).IsTrue();

        title.AsSpan().Fill((byte)'?');
        await Assert.That(HeadingSlugifier.SlugifyToBytes(title).AsSpan().SequenceEqual(FallbackSlug)).IsTrue();
    }

    /// <summary>Basic ASCII slugification.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BasicAsciiSlug() =>
        await Assert.That(HeadingSlugifier.SlugifyToBytes("Hello World"u8).AsSpan().SequenceEqual("hello-world"u8))
            .IsTrue();

    /// <summary>ASCII range edges and each whitespace separator take the same slug path.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ClassifiesAsciiBoundariesAndWhitespace()
    {
        var slug = HeadingSlugifier.SlugifyToBytes("/09:@AZ[`az{_\tA\rB\nC \u007fD\vE\fF"u8);
        await Assert.That(Encoding.UTF8.GetString(slug)).IsEqualTo("09azaz_-a-b-c-def");
    }

    /// <summary>Punctuation collapses and trims.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TrimsLeadingAndTrailingPunctuation() =>
        await Assert.That(HeadingSlugifier.SlugifyToBytes("  ~!Foo --- Bar?? "u8).AsSpan().SequenceEqual("foo-bar"u8))
            .IsTrue();

    /// <summary>Empty / pure-punctuation input gets fallback.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmptyInputFallsBackToSection()
    {
        await Assert.That(HeadingSlugifier.SlugifyToBytes("???"u8).AsSpan().SequenceEqual(FallbackSlug)).IsTrue();
        await Assert.That(HeadingSlugifier.SlugifyToBytes(default).AsSpan().SequenceEqual(FallbackSlug)).IsTrue();
    }

    /// <summary>Duplicates within a page get numeric suffixes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DuplicateSlugsGetSuffixes()
    {
        const int headingCount = 3;
        const int collisionCount = 2;
        byte[] html = [.. "<h2>Intro</h2><h2>Intro</h2><h2>Intro</h2>"u8];
        var headings = HeadingScanner.Scan(html);
        var (slugged, collisions) = HeadingSlugifier.AssignSlugs(html, headings);
        await Assert.That(slugged.Length).IsEqualTo(headingCount);
        await Assert.That(slugged[0].Slug.AsSpan().SequenceEqual("intro"u8)).IsTrue();
        await Assert.That(slugged[1].Slug.AsSpan().SequenceEqual("intro_1"u8)).IsTrue();
        await Assert.That(slugged[2].Slug.AsSpan().SequenceEqual("intro_2"u8)).IsTrue();
        await Assert.That(collisions).IsEqualTo(collisionCount);
    }

    /// <summary>Existing id is preserved as the base slug.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExistingIdIsRespected()
    {
        byte[] html = [.. "<h2 id=\"custom\">Heading</h2>"u8];
        var headings = HeadingScanner.Scan(html);
        var (slugged, _) = HeadingSlugifier.AssignSlugs(html, headings);
        await Assert.That(slugged[0].Slug.AsSpan().SequenceEqual("custom"u8)).IsTrue();
    }

    /// <summary>SlugifyToBytes handles ASCII direct without round-tripping through string.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SlugifyToBytesAscii() =>
        await Assert.That(HeadingSlugifier.SlugifyToBytes("HELLO-World_42"u8).AsSpan().SequenceEqual("hello-world_42"u8))
            .IsTrue();

    /// <summary>SlugifyToBytes returns the fallback when input strips to nothing.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SlugifyToBytesFallback() =>
        await Assert.That(HeadingSlugifier.SlugifyToBytes("???"u8).AsSpan().SequenceEqual(FallbackSlug)).IsTrue();
}
