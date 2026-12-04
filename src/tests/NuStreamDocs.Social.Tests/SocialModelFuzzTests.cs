// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Social.Tests;

/// <summary>Models the contract across source metadata, head tags and generated social SVG cards.</summary>
public sealed class SocialModelFuzzTests
{
    /// <summary>Fixed seed for generated metadata and descriptions.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Samples per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum generated label length.</summary>
    private const int MaxLabelLength = 10;

    /// <summary>Maximum token count across descriptions shorter and longer than the byte limit.</summary>
    private const int MaxTokens = 128;

    /// <summary>Expected UTF-8 byte budget before the ellipsis.</summary>
    private const int DescriptionLimit = 160;

    /// <summary>Boundary of the emitted JSON-LD script.</summary>
    private const string JsonOpen = """<script type="application/ld+json">""";

    /// <summary>ASCII, multibyte and removed characters used to compose descriptions.</summary>
    private static readonly string[] DescriptionTokens = ["a", "\t", " ", "é", "吧", "🌱", "`", "*"];

    /// <summary>Gets a generated route-safe label.</summary>
    private static Gen<string> Labels => Gen.String[Gen.Char.AlphaNumeric, 1, MaxLabelLength];

    /// <summary>Markdown punctuation is removed and truncation preserves UTF-8 rune boundaries.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void DescriptionMatchesRuneBasedModel() =>
        Gen.Int[0, DescriptionTokens.Length - 1].Select(static index => DescriptionTokens[index]).Array[0, MaxTokens].Sample(
            VerifyDescription,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Generated inputs and settings control emitted head tags and decoded structured metadata.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void HeadTagsAndStructuredDataAgree() =>
        Gen.Select(Labels, Gen.Bool, Gen.Bool, Gen.Bool, Gen.Bool).Sample(
            VerifyHead,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>SVG title, description and color settings round-trip through an XML parser.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SvgCardKeepsLiteralTextAndConfiguredColors() =>
        Labels.Sample(VerifyCard, seed: Seed, iter: Samples, threads: 1);

    /// <summary>A long run of whitespace only triggers truncation if more visible text follows it.</summary>
    /// <param name="tail">Empty or one visible character after the whitespace.</param>
    /// <param name="expected">Expected visible result.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("", "start")]
    [Arguments("end", "start...")]
    public async Task FormattedDescriptionHandlesWhitespaceBeyondTheByteBudget(string tail, string expected)
    {
        var raw = Encoding.UTF8.GetBytes($"**start**{new string(' ', DescriptionLimit)}{tail}");
        var actual = SocialMetadataExtractor.TruncateDescription(raw);
        await Assert.That(Encoding.UTF8.GetString(actual)).IsEqualTo(expected);
    }

    /// <summary>Checks byte truncation against complete Unicode scalar values.</summary>
    /// <param name="tokens">Generated Unicode and Markdown punctuation.</param>
    /// <returns>True when UTF-8 metadata equals the independent string model.</returns>
    private static bool VerifyDescription(string[] tokens)
    {
        var raw = string.Concat(tokens);
        var clean = raw.Replace("`", string.Empty, StringComparison.Ordinal).Replace("*", string.Empty, StringComparison.Ordinal).Trim(' ', '\t');
        var expected = clean;
        if (Encoding.UTF8.GetByteCount(clean) > DescriptionLimit)
        {
            StringBuilder prefix = new();
            var bytes = 0;
            foreach (var rune in clean.EnumerateRunes())
            {
                bytes += rune.Utf8SequenceLength;
                if (bytes > DescriptionLimit)
                {
                    break;
                }

                _ = prefix.Append(rune);
            }

            expected = $"{prefix.ToString().TrimEnd(' ', '\t')}...";
        }

        var result = SocialMetadataExtractor.TruncateDescription(Encoding.UTF8.GetBytes(raw));
        return result.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(expected));
    }

    /// <summary>Checks social metadata precedence, options and image URL selection.</summary>
    /// <param name="label">Generated route and metadata label.</param>
    /// <param name="frontmatterTitle">Whether to assign a title in frontmatter.</param>
    /// <param name="openGraph">Whether to emit OpenGraph metadata.</param>
    /// <param name="twitter">Whether to emit Twitter metadata.</param>
    /// <param name="explicitImage">Whether to override the generated image with a local asset.</param>
    /// <returns>True when HTML and JSON-LD match the generated metadata.</returns>
    private static bool VerifyHead(string label, bool frontmatterTitle, bool openGraph, bool twitter, bool explicitImage)
    {
        var source = new StringBuilder("---\r\n");
        if (frontmatterTitle)
        {
            _ = source.Append("title: 'Café & ").Append(label).Append("'\r\n");
        }

        if (explicitImage)
        {
            _ = source.Append("image: /manual.png\r\n");
        }

        _ = source.Append("---\r\n# Body heading\r\n\r\nLearn **about** this page.");
        var options = SocialOptions.Default with { EmitOpenGraph = openGraph, EmitTwitterCard = twitter };
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext page = new($"guide/{label}.md", Encoding.UTF8.GetBytes(source.ToString()), "<html><head></head><body></body></html>"u8, output);
        new SocialPlugin(options).PostRender(in page);
        var html = Encoding.UTF8.GetString(output.WrittenSpan);
        if (html.Contains("""property="og:title" """, StringComparison.Ordinal) != openGraph
            || html.Contains("""name="twitter:title" """, StringComparison.Ordinal) != twitter)
        {
            return false;
        }

        var start = html.IndexOf(JsonOpen, StringComparison.Ordinal) + JsonOpen.Length;
        var end = html.IndexOf("</script>", start, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(html.AsMemory(start, end - start));
        var root = json.RootElement;
        var expectedImage = explicitImage ? "/manual.png" : $"/assets/social/guide-{label.ToLowerInvariant()}.svg";
        return root.GetProperty("headline").GetString() == (frontmatterTitle ? $"Café & {label}" : "Body heading")
            && root.GetProperty("description").GetString() == "Learn about this page."
            && root.GetProperty("image").GetString() == expectedImage;
    }

    /// <summary>Checks that the SVG stores literal text and correct color attributes.</summary>
    /// <param name="label">Generated card label.</param>
    /// <returns>True when the document and its visible text match the model.</returns>
    private static bool VerifyCard(string label)
    {
        var title = $"Café <{label}> & docs";
        var options = SocialOptions.Default with { BackgroundColor = [.. "#013579"u8], AccentColor = [.. "#8bdace"u8] };
        ArrayBufferWriter<byte> output = new();
        SocialSvgGenerator.WriteCard(output, Encoding.UTF8.GetBytes(title), "A < B & C"u8, "Docs"u8, "https://example.test/"u8, options);
        var svg = XElement.Parse(Encoding.UTF8.GetString(output.WrittenSpan));
        var ns = svg.Name.Namespace;
        XElement[] rectangles = [.. svg.Elements(ns + "rect")];
        XElement[] labels = [.. svg.Elements(ns + "text")];
        return svg.Name.LocalName == "svg"
            && (string?)svg.Attribute("viewBox") == "0 0 1200 630"
            && (string?)svg.Attribute("aria-label") == title
            && rectangles is [var background, _, var accent]
            && (string?)background.Attribute("fill") == "#013579"
            && (string?)accent.Attribute("fill") == "#8bdace"
            && labels is [_, _, var description, var footer]
            && description.Value == "A < B & C"
            && footer.Value == "https://example.test";
    }
}
