// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using CsCheck;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Images.Tests;

/// <summary>Models image headers and the final HTML image attributes.</summary>
public sealed class ImageModelFuzzTests
{
    /// <summary>Fixed seed for generated image inputs.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Number of generated inputs per property.</summary>
    private const int Samples = 128;

    /// <summary>Largest dimension that fits all the binary variants in the model.</summary>
    private const ushort MaximumDimension = 8192;

    /// <summary>Start of the two PNG dimensions.</summary>
    private const int PngOffset = 16;

    /// <summary>Start of the two GIF dimensions.</summary>
    private const int GifOffset = 6;

    /// <summary>Start of the two JPEG dimensions.</summary>
    private const int JpegOffset = 7;

    /// <summary>Start of the two VP8X dimensions.</summary>
    private const int WebpOffset = 24;

    /// <summary>Start of the two ISO BMFF image dimensions.</summary>
    private const int AvifOffset = 24;

    /// <summary>Layout separators accepted by XML.</summary>
    private static readonly string[] Whitespace = [" ", "\t", "\n", "\r\n"];

    /// <summary>Binary formats preserve independent nonzero dimensions and reject a missing payload byte.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void HeaderDecodersRecoverGeneratedDimensions() =>
        Gen.Select(Gen.UShort[1, MaximumDimension], Gen.UShort[1, MaximumDimension]).Sample(
            VerifyBinaryHeaders,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>SVG dimensions survive layout whitespace and either XML quote character.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SvgLengthsIgnoreXmlWhitespace() =>
        Gen.Select(Gen.UShort[1, MaximumDimension], Gen.UShort[1, MaximumDimension], Gen.Int[0, Whitespace.Length - 1].Select(static index => Whitespace[index]), Gen.Bool).Sample(
            VerifySvgHeader,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Existing and generated attributes agree with the requested load, decode, and figure policies.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PostRenderAppliesImagePoliciesWithoutTouchingExistingDimensions() =>
        Gen.Select(Gen.Bool, Gen.Bool, Gen.Bool, Gen.Bool).Sample(
            VerifyHtml,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>A neighboring directory cannot qualify by sharing the document root's name prefix.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task CandidatePathMustStayWithinDirectoryBoundary()
    {
        DirectoryPath root = new(Path.Combine(Path.GetTempPath(), "media-docs"));
        var outside = ImagesPlugin.ResolveCandidateFilePath(root, default, "../media-docs-neighbor/banner.png"u8);
        var inside = ImagesPlugin.ResolveCandidateFilePath(new(Path.TrimEndingDirectorySeparator(root.Value) + Path.DirectorySeparatorChar), default, "banner.png"u8);
        var equal = ImagesPlugin.ResolveCandidateFilePath(root, default, "."u8);

        await Assert.That(outside).IsNull();
        await Assert.That(inside).IsEqualTo(Path.Combine(root.Value, "banner.png"));
        await Assert.That(equal).IsEqualTo(root.Value);
    }

    /// <summary>An exhausted SVG attribute is not mistaken for a dimension.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task SvgAttributeWithoutValueAfterWhitespaceIsRejected() =>
        await Assert.That(ImageHeaderReader.TryReadDimensions("<svg height=\"8\" width= \t ></svg>"u8, out _)).IsFalse();

    /// <summary>Binary headers are encoded by the BCL and compared with their original model dimensions.</summary>
    /// <param name="width">Generated pixel width.</param>
    /// <param name="height">Generated pixel height.</param>
    /// <returns>True when each supported container resolves the expected dimensions.</returns>
    private static bool VerifyBinaryHeaders(ushort width, ushort height)
    {
        byte[] png = [0x89, .. "PNG\r\n\x1a\n\0\0\0\rIHDR\0\0\0\0\0\0\0\0"u8];
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(PngOffset), width);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(PngOffset + sizeof(uint)), height);
        byte[] gif = [.. "GIF89a\0\0\0\0"u8];
        BinaryPrimitives.WriteUInt16LittleEndian(gif.AsSpan(GifOffset), width);
        BinaryPrimitives.WriteUInt16LittleEndian(gif.AsSpan(GifOffset + sizeof(ushort)), height);
        byte[] jpeg = [0xff, 0xd8, 0xff, 0xc0, 0, 7, 8, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(JpegOffset), height);
        BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(JpegOffset + sizeof(ushort)), width);
        byte[] webp = [.. "RIFF\0\0\0\0WEBPVP8X\0\0\0\0\0\0\0\0\0\0\0\0\0\0"u8];
        BinaryPrimitives.WriteUInt16LittleEndian(webp.AsSpan(WebpOffset), (ushort)(width - 1));
        BinaryPrimitives.WriteUInt16LittleEndian(webp.AsSpan(WebpOffset + sizeof(ushort) + 1), (ushort)(height - 1));
        byte[] avif = [.. "\0\0\0\x10"u8, .. "ftypavif\0\0\0\0ispe\0\0\0\0\0\0\0\0\0\0\0\0"u8];
        BinaryPrimitives.WriteUInt32BigEndian(avif.AsSpan(AvifOffset), width);
        BinaryPrimitives.WriteUInt32BigEndian(avif.AsSpan(AvifOffset + sizeof(uint)), height);
        var expected = new ImageDimensions(width, height);
        return Matches(png, expected) && Matches(gif, expected) && Matches(jpeg, expected) && Matches(webp, expected) && Matches(avif, expected);
    }

    /// <summary>Checks successful decoding and rejection of the same header when truncated.</summary>
    /// <param name="header">Generated complete header.</param>
    /// <param name="expected">Expected intrinsic dimensions.</param>
    /// <returns>True when recognition and truncation match the model.</returns>
    private static bool Matches(ReadOnlySpan<byte> header, ImageDimensions expected) =>
        ImageHeaderReader.TryReadDimensions(header, out var dimensions)
        && dimensions == expected
        && !ImageHeaderReader.TryReadDimensions(header[..^1], out _);

    /// <summary>Checks explicit lengths and a percentage-sized SVG whose aspect ratio comes from its view box.</summary>
    /// <param name="width">Generated pixel width.</param>
    /// <param name="height">Generated pixel height.</param>
    /// <param name="whitespace">XML layout whitespace.</param>
    /// <param name="singleQuote">Whether to use single quotes.</param>
    /// <returns>True when both SVG forms return the requested dimensions.</returns>
    private static bool VerifySvgHeader(ushort width, ushort height, string whitespace, bool singleQuote)
    {
        var quote = singleQuote ? '\'' : '"';
        var explicitSize = string.Create(CultureInfo.InvariantCulture, $"<svg width{whitespace}={whitespace}{quote}{width}px{quote} height{whitespace}={quote}{height}{quote}/>");
        var viewBox = string.Create(CultureInfo.InvariantCulture, $"<svg width=\"100%\" height=\"100%\" viewBox{whitespace}={quote}0,0{whitespace}{width},{height}{quote}/>");
        var expected = new ImageDimensions(width, height);
        return ImageHeaderReader.TryReadDimensions(Encoding.UTF8.GetBytes(explicitSize), out var explicitResult)
            && explicitResult == expected
            && ImageHeaderReader.TryReadDimensions(Encoding.UTF8.GetBytes(viewBox), out var viewBoxResult)
            && viewBoxResult == expected;
    }

    /// <summary>Checks nonlocal images through the plugin and verifies rendered elements with an XML reader.</summary>
    /// <param name="enabled">Whether to run the policy.</param>
    /// <param name="eager">Whether the first image loads eagerly.</param>
    /// <param name="decode">Whether to add async decoding.</param>
    /// <param name="wrap">Whether to create a captioned figure around a titled image.</param>
    /// <returns>True when the elements match the expected policy.</returns>
    private static bool VerifyHtml(bool enabled, bool eager, bool decode, bool wrap)
    {
        var source =
            """
            <article><img src="https://images.example.test/one.png" title="White &amp; blue"/>
            <figure><img width="20" height="10" title="Inside" src="https://images.example.test/inside.png"/></figure></article>
            """u8;
        var options = ImagesOptions.Default with { Enabled = enabled, EagerFirstCount = eager ? 1 : 0, AsyncDecoding = decode, WrapTitledInFigure = wrap };
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext page = new("guide.md", default, source, output);
        new ImagesPlugin(options).PostRender(in page);
        if (!enabled)
        {
            return output.WrittenSpan.SequenceEqual(source);
        }

        var article = XElement.Parse(Encoding.UTF8.GetString(output.WrittenSpan));
        XElement[] images = [.. article.Descendants("img")];
        XElement[] captions = [.. article.Descendants("figcaption")];
        return images is [var first, var inside]
            && MatchesAttributes(first, inside, eager, decode)
            && (wrap ? captions is [var caption] && caption.Value == "White & blue" : captions is []);
    }

    /// <summary>Checks generated policies and preservation of declarations.</summary>
    /// <param name="first">First image in the article.</param>
    /// <param name="inside">Image previously nested in a figure element.</param>
    /// <param name="eager">Whether the first image loads eagerly.</param>
    /// <param name="decode">Whether decoding is asynchronous.</param>
    /// <returns>True when the expected attributes agree.</returns>
    private static bool MatchesAttributes(XElement first, XElement inside, bool eager, bool decode) =>
        (string?)first.Attribute("loading") == (eager ? "eager" : "lazy")
            && (string?)inside.Attribute("loading") == "lazy"
            && (string?)first.Attribute("decoding") == (decode ? "async" : null)
            && (string?)inside.Attribute("width") == "20"
            && (string?)inside.Attribute("height") == "10";
}
