// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Lightbox.Tests;

/// <summary>Models image ownership and Lightbox head output under generated options and HTML.</summary>
public class LightboxModelFuzzTests
{
    /// <summary>Reproducible seed.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Examples per model.</summary>
    private const int Samples = 128;

    /// <summary>Maximum generated slug length.</summary>
    private const int MaximumWordLength = 16;

    /// <summary>Maximum number of image pairs.</summary>
    private const int MaximumImages = 6;

    /// <summary>Gets valid identifiers and paths to combine with HTML markup.</summary>
    private static Gen<string> Words => Gen.String[Gen.Char.AlphaNumeric, 1, MaximumWordLength];

    /// <summary>Every standalone screenshot is wrapped and existing links stay unchanged.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ImagePairsPreserveTheirOriginalLinkOwnership() =>
        Gen.Select(Words.Array[0, MaximumImages], Gen.Bool).Sample(
            VerifyImagePairs,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Only real tag boundaries and real source attributes determine where a wrapper goes.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void QuotedAnglesAndAttributeLookalikesStayInsideTheirTags() =>
        Gen.Select(Words, Gen.Bool).Sample(
            VerifyQuotedImage,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Image-looking markup in comments and raw text is not a rendered image.</summary>
    /// <param name="element">Element whose content is text rather than markup.</param>
    [Test]
    [Arguments("script")]
    [Arguments("style")]
    [Arguments("textarea")]
    [Arguments("title")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CommentsAndRawTextAreNotImageMarkup(string element) =>
        Words.Sample(word => VerifyNonMarkup(word, element), seed: Seed, iter: Samples, threads: 1);

    /// <summary>Head CSS, script and wrapping options are independent.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void GeneratedOptionsControlEachHook() =>
        Gen.Select(Words, Gen.Bool, Gen.Bool, Gen.Bool).Sample(
            VerifyOptions,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Checks a document with independently wrapped and prelinked image pairs.</summary>
    /// <param name="words">Image filename suffixes.</param>
    /// <param name="selfClose">Whether images use XHTML closing syntax.</param>
    /// <returns>True when the output and count match the generated model.</returns>
    private static bool VerifyImagePairs(string[] words, bool selfClose)
    {
        var source = new StringBuilder("<main>");
        var expected = new StringBuilder("<main>");
        var end = selfClose ? " />" : ">";
        foreach (var word in words)
        {
            var url = $"/images/{word}.png";
            var image = $"<img src=\"{url}\" alt=\"Café\"{end}";
            var linked = $"<a href=\"/detail/{word}\">{image}</a>";
            _ = source.Append(image).Append(linked);
            _ = expected.Append(Wrap(url, image, "zoom")).Append(linked);
        }

        _ = source.Append("</main>");
        _ = expected.Append("</main>");
        return Rewrite(source.ToString()) == (words.Length, expected.ToString());
    }

    /// <summary>Checks angles and a fake attribute inside differently quoted attribute values.</summary>
    /// <param name="word">Generated path.</param>
    /// <param name="sourceFirst">Whether the real source precedes the other attributes.</param>
    /// <returns>True when only the real standalone image receives its complete wrapper.</returns>
    private static bool VerifyQuotedImage(string word, bool sourceFirst)
    {
        var path = $"/{word}.png";
        var source = $"src=\"{path}\"";
        const string otherAttributes = """alt="a > b" title='mentions src="/decoy.png" here'""";
        var image = sourceFirst ? $"<img {source} {otherAttributes}>" : $"<img {otherAttributes} {source}>";
        var linked = $"<a title=\"a > </a> b\" href=\"/detail\">{image}</a>";
        var expected = linked + Wrap(path, image, "zoom");
        return Rewrite(linked + image) == (1, expected);
    }

    /// <summary>Checks both comments and raw text containing image-looking strings.</summary>
    /// <param name="word">Image filename suffix.</param>
    /// <param name="element">Element whose content is text.</param>
    /// <returns>True when the fragment is passed through byte for byte.</returns>
    private static bool VerifyNonMarkup(string word, string element)
    {
        var image = $"<img src=\"/{word}.png\">";
        var source = $"<!-- clue > {image} --><{element}>example '{image}';</{element}>";
        return Rewrite(source) == (0, source);
    }

    /// <summary>Checks the optional head assets and public post-render rewrite probe.</summary>
    /// <param name="word">Path and selector suffix.</param>
    /// <param name="css">Whether stylesheet output is enabled.</param>
    /// <param name="script">Whether script output is enabled.</param>
    /// <param name="wrap">Whether image wrapping is enabled.</param>
    /// <returns>True when configuration affects only its selected action.</returns>
    private static bool VerifyOptions(string word, bool css, bool script, bool wrap)
    {
        var stem = $"/assets/{word}";
        var selector = $"zoom-{word}";
        var options = new LightboxOptions(
            css ? Encoding.UTF8.GetBytes($"{stem}.css") : [],
            script ? Encoding.UTF8.GetBytes($"{stem}.js") : [],
            wrap,
            Encoding.UTF8.GetBytes(selector));
        LightboxPlugin plugin = new(options);
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        var html = Encoding.UTF8.GetString(sink.WrittenSpan);
        return html.Contains($"href=\"{stem}.css\"", StringComparison.Ordinal) == css
            && html.Contains($"src=\"{stem}.js\"", StringComparison.Ordinal) == script
            && html.Contains($"selector:'.{selector}'", StringComparison.Ordinal) == script
            && VerifyPluginRewrite(plugin, selector, wrap);
    }

    /// <summary>Checks that the plugin's normal entry point obeys the configured selector.</summary>
    /// <param name="plugin">Configured plugin.</param>
    /// <param name="selector">Expected class on the wrapping anchor.</param>
    /// <param name="wrap">Whether image wrapping is enabled.</param>
    /// <returns>True when either the correctly wrapped page or original page is returned.</returns>
    private static bool VerifyPluginRewrite(LightboxPlugin plugin, string selector, bool wrap)
    {
        var bytes = """<img src="/picture.png">"""u8;
        if (!plugin.NeedsRewrite(bytes))
        {
            return !wrap;
        }

        ArrayBufferWriter<byte> sink = new();
        PagePostRenderContext context = new("image.md", default, bytes, sink);
        plugin.PostRender(in context);
        return wrap && Encoding.UTF8.GetString(sink.WrittenSpan) == Wrap("/picture.png", Encoding.UTF8.GetString(bytes), selector);
    }

    /// <summary>Assembles the expected anchor around an unchanged image tag.</summary>
    /// <param name="path">Image URL.</param>
    /// <param name="image">Original image tag.</param>
    /// <param name="selector">Wrapping class.</param>
    /// <returns>Expected HTML.</returns>
    private static string Wrap(string path, string image, string selector) => $"<a href=\"{path}\" class=\"{selector}\">{image}</a>";

    /// <summary>Invokes the public image rewriter.</summary>
    /// <param name="source">UTF-8 HTML source as text.</param>
    /// <returns>Number of wrapped images and complete output text.</returns>
    private static (int Wrapped, string Output) Rewrite(string source)
    {
        ArrayBufferWriter<byte> sink = new();
        var wrapped = ImageWrapper.Rewrite(Encoding.UTF8.GetBytes(source), "zoom"u8, sink);
        return (wrapped, Encoding.UTF8.GetString(sink.WrittenSpan));
    }
}
