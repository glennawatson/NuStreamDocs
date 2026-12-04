// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;

namespace NuStreamDocs.Lightbox.Tests;

/// <summary>Behavior tests for <c>ImageWrapper</c>.</summary>
public class ImageWrapperTests
{
    /// <summary>Expected image count.</summary>
    private const int ExpectedImageCount = 2;

    /// <summary>Gets the lightbox class bytes.</summary>
    private static ReadOnlySpan<byte> LightboxClass => "glightbox"u8;

    /// <summary>Empty alternative text leaves an image decorative rather than giving it an unnamed link.</summary>
    /// <param name="alt">Attribute spelling used by a decorative image.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("alt=\"\"")]
    [Arguments("alt=' '")]
    public async Task DecorativeImagesStayOutsideLinks(string alt)
    {
        var html = $"<img src=\"/logo.svg\" {alt}>";
        var writer = new ArrayBufferWriter<byte>();
        var count = ImageWrapper.Rewrite(Encoding.UTF8.GetBytes(html), LightboxClass, writer);

        await Assert.That(count).IsEqualTo(0);
        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo(html);
    }

    /// <summary>Only a real opt-out attribute suppresses Lightbox on a named image.</summary>
    /// <param name="attributes">Attributes after the image address.</param>
    /// <param name="expected">Expected number of generated links.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("alt=\"logo\" data-no-lightbox", 0)]
    [Arguments("alt=\"logo\" data-no-lightbox=\"\"", 0)]
    [Arguments("alt=\"logo data-no-lightbox yes\"", 1)]
    [Arguments("alt=\"logo\" data-no-lightbox-label=\"named\"", 1)]
    [Arguments("alt=\"logo\" title=\"unfinished", 0)]
    public async Task SupportsPerImageOptOut(string attributes, int expected)
    {
        var html = $"<img src=\"/mark.svg\" {attributes}>";
        ArrayBufferWriter<byte> output = new();
        var wrapped = ImageWrapper.Rewrite(Encoding.UTF8.GetBytes(html), LightboxClass, output);

        await Assert.That(wrapped).IsEqualTo(expected);
    }

    /// <summary>Standalone images get wrapped in a glightbox anchor.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WrapsStandaloneImage()
    {
        var input = "<p><img src=\"/img/foo.png\" alt=\"foo\"></p>"u8;
        ArrayBufferWriter<byte> sink = new();
        var wrapped = ImageWrapper.Rewrite(input, LightboxClass, sink);

        var result = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(wrapped).IsEqualTo(1);
        await Assert.That(result)
            .IsEqualTo(
                "<p><a href=\"/img/foo.png\" class=\"glightbox\"><img src=\"/img/foo.png\" alt=\"foo\"></a></p>");
    }

    /// <summary>Images that are already inside an anchor are left alone.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SkipsImagesAlreadyInsideAnchor()
    {
        var input = "<a href=\"https://example.com\"><img src=\"/img/foo.png\"></a>"u8;
        ArrayBufferWriter<byte> sink = new();
        var wrapped = ImageWrapper.Rewrite(input, LightboxClass, sink);

        var result = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(wrapped).IsEqualTo(0);
        await Assert.That(result).IsEqualTo("<a href=\"https://example.com\"><img src=\"/img/foo.png\"></a>");
    }

    /// <summary>Multiple standalone images all get wrapped.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WrapsEveryStandaloneImage()
    {
        var input = "<img src=\"a.png\"><img src=\"b.png\">"u8;
        ArrayBufferWriter<byte> sink = new();
        var wrapped = ImageWrapper.Rewrite(input, LightboxClass, sink);

        var result = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(wrapped).IsEqualTo(ExpectedImageCount);
        await Assert.That(result.Contains("href=\"a.png\"", StringComparison.Ordinal)).IsTrue();
        await Assert.That(result.Contains("href=\"b.png\"", StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>Plain trailing text and images without a complete source attribute pass through verbatim.</summary>
    /// <param name="html">Input without an image the plugin can wrap.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("Plain text")]
    [Arguments("<img alt=\"no source\"> trailing text")]
    [Arguments("<img src=\"\" alt=\"empty source\">")]
    [Arguments("<img src=\"unfinished")]
    [Arguments("<img src=\"whole-source.png\"")]
    [Arguments("<img src='single-quoted.png'>")]
    [Arguments("<")]
    public async Task CannotWrap_LeavesOriginalHtmlUnchanged(string html)
    {
        ArrayBufferWriter<byte> sink = new();
        var wrapped = ImageWrapper.Rewrite(Encoding.UTF8.GetBytes(html), LightboxClass, sink);

        await Assert.That(wrapped).IsEqualTo(0);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo(html);
    }

    /// <summary>Wrapping requires a nonempty class for the generated anchor.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptySelector_IsRejected() =>
        await Assert.That(static () => ImageWrapper.Rewrite("<img src=\"a.png\">"u8, [], new ArrayBufferWriter<byte>()))
            .Throws<ArgumentException>();
}
