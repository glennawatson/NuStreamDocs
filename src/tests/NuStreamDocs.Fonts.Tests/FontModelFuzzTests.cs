// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Fonts.Tests;

/// <summary>Models font metrics, CSS provider descriptors, and text-driven subset selection without downloading fonts.</summary>
public sealed class FontModelFuzzTests
{
    /// <summary>Fixed seed for generated local fonts and stylesheet metadata.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Examples per property.</summary>
    private const int Samples = 128;

    /// <summary>Generated offline file builds.</summary>
    private const int LocalSamples = 32;

    /// <summary>Number of hash bytes represented in the local asset filename.</summary>
    private const int AssetHashBytes = 8;

    /// <summary>Weight eligible for the optional preload link.</summary>
    private const int PreloadWeight = 400;

    /// <summary>Largest generated metric value.</summary>
    private const short MetricMax = 2000;

    /// <summary>Smallest generated descender value.</summary>
    private const short DescenderMin = -900;

    /// <summary>Codepoints per recorded block.</summary>
    private const int BlockSize = 256;

    /// <summary>Last block of the Basic Multilingual Plane.</summary>
    private const int LastBlock = 255;

    /// <summary>First block past the surrogate range.</summary>
    private const int AfterSurrogates = 0xe0;

    /// <summary>Last block before the surrogate range.</summary>
    private const int BeforeSurrogates = 0xd7;

    /// <summary>Maximum generated subset label length.</summary>
    private const int MaxLabelLength = 15;

    /// <summary>Maximum generated numeric weight.</summary>
    private const int MaximumWeight = 900;

    /// <summary>Same generated metrics survive the two offline containers.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SfntAndWoff2RecoverTheOriginalMetrics() =>
        Gen.Select(Gen.Short[1, MetricMax], Gen.Short[1, MetricMax], Gen.Short[DescenderMin, -1], Gen.Short[0, MetricMax], Gen.Short[1, MetricMax]).Sample(
            VerifyMetrics,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Stylesheet faces retain the supplied URL, weight range start, style and subset label.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void StylesheetDescriptorsPreserveGeneratedMetadata() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaxLabelLength], Gen.Int[1, MaximumWeight], Gen.Bool, Gen.Bool).Sample(
            VerifyDescriptors,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Subset overlap agrees with its independent block model.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void UnicodeRangesMatchOnlyRecordedBlocks() =>
        Gen.Select(Gen.Int[1, LastBlock], Gen.Int[1, LastBlock], Gen.Bool).Sample(
            VerifyBlock,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Content-addressed offline font assets agree with their generated CSS and preload links.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task LocalFontAssetsAgreeWithCssAndPreload(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Short[1, MetricMax], Gen.String[Gen.Char.AlphaNumeric, 1, MaxLabelLength], Gen.Bool).SampleAsync(
            (metric, label, preload) => VerifyLocalFontAsync(metric, label, preload, cancellationToken),
            seed: Seed,
            iter: LocalSamples,
            threads: 1);

    /// <summary>Oversized hex entries do not wrap and select an unrelated subset.</summary>
    /// <param name="range">CSS Unicode range entry.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("U+100000000")]
    [Arguments("U+100000000-1000000ff")]
    [Arguments("U+1000000??")]
    public async Task OverflowingUnicodeRangeDoesNotSelectLatin(string range)
    {
        var seen = UnicodeRangeMatcher.NewSeenBlocks();
        await Assert.That(UnicodeRangeMatcher.Overlaps(Encoding.UTF8.GetBytes(range), seen)).IsFalse();
    }

    /// <summary>Checks font decoding against the values provided to the independent container builders.</summary>
    /// <param name="em">Units per em.</param>
    /// <param name="ascender">Ascender height.</param>
    /// <param name="descender">Descender height.</param>
    /// <param name="gap">Interline gap.</param>
    /// <param name="height">Height of a lowercase letter.</param>
    /// <returns>True when both formats produce the original metrics.</returns>
    private static bool VerifyMetrics(short em, short ascender, short descender, short gap, short height)
    {
        var expected = new FontMetrics(em, ascender, descender, gap, height, ascender);
        var sfnt = StubFont.BuildSfnt((ushort)em, ascender, descender, gap, height, ascender);
        var woff2 = StubFont.BuildWoff2((ushort)em, ascender, descender, gap, height, ascender);
        return FontMetricsReader.Read(sfnt) == expected
            && FontMetricsReader.Read(woff2) == expected;
    }

    /// <summary>Checks generated provider declarations without using a live HTTP provider.</summary>
    /// <param name="label">Subset label and fixture URL component.</param>
    /// <param name="weight">Minimum weight.</param>
    /// <param name="italic">Whether the face is italic.</param>
    /// <param name="quote">Whether to quote the URL.</param>
    /// <returns>True when parsing retains each field.</returns>
    private static bool VerifyDescriptors(string label, int weight, bool italic, bool quote)
    {
        const string range = "U+0400-045F";
        var url = $"https://fonts.example.test/{label}.woff2";
        var urlValue = quote ? $"\"{url}\"" : url;
        var css = string.Create(
            CultureInfo.InvariantCulture,
            $$"""
            /* {{label}} */
            @font-face {
                FONT-STYLE: {{(italic ? "italic" : "normal")}};
                font-weight: {{weight}} 950;
                src: url({{urlValue}});
                unicode-range: {{range}};
            }
            """);
        var faces = Css2StylesheetParser.Parse(Encoding.UTF8.GetBytes(css));
        return faces is [var face]
            && face.Weight == weight
            && face.Style == (italic ? FontStyle.Italic : FontStyle.Normal)
            && face.Woff2Url.Value == url
            && Encoding.UTF8.GetString(face.SubsetName) == label
            && face.UnicodeRange.AsSpan().SequenceEqual("U+0400-045F"u8);
    }

    /// <summary>Checks CSS's single-value and wildcard form against an independently selected Unicode block.</summary>
    /// <param name="seenBlock">Block whose rune is present in the text.</param>
    /// <param name="queryBlock">Block requested by the CSS entry.</param>
    /// <param name="wildcard">Whether to emit a wildcard range.</param>
    /// <returns>True when the same blocks overlap.</returns>
    private static bool VerifyBlock(int seenBlock, int queryBlock, bool wildcard)
    {
        var actualBlock = seenBlock is > BeforeSurrogates and < AfterSurrogates ? AfterSurrogates : seenBlock;
        var rune = new Rune(actualBlock * BlockSize);
        var text = Encoding.UTF8.GetBytes(rune.ToString());
        var seen = UnicodeRangeMatcher.NewSeenBlocks();
        UnicodeRangeMatcher.MarkSeen(text, seen);
        var css = wildcard
            ? string.Create(CultureInfo.InvariantCulture, $"U+{queryBlock:x2}??")
            : string.Create(CultureInfo.InvariantCulture, $"U+{(queryBlock * BlockSize) + 1:x4}");
        return UnicodeRangeMatcher.Overlaps(Encoding.UTF8.GetBytes(css), seen) == (queryBlock == actualBlock);
    }

    /// <summary>Configures the plugin against one generated local font and compares artifacts.</summary>
    /// <param name="metric">Variable font body length metric.</param>
    /// <param name="label">Family label.</param>
    /// <param name="preload">Whether a preload link is requested.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>True when CSS and the optional preload refer to the exact font.</returns>
    private static async Task<bool> VerifyLocalFontAsync(short metric, string label, bool preload, CancellationToken cancellationToken)
    {
        const string sourceName = "fixture.woff2";
        const string outputDirectory = "assets/fonts";
        using TempDir directory = new();
        var content = StubFont.BuildWoff2((ushort)metric, metric, (short)-metric, 0, metric, metric);
        await File.WriteAllBytesAsync(Path.Combine(directory.Root, sourceName), content, cancellationToken);
        var family = Encoding.UTF8.GetBytes(label);
        var face = new FontFace(
            family,
            family,
            FontProviderKind.Local,
            [PreloadWeight],
            [FontStyle.Normal],
            [],
            FontDisplay.Swap,
            preload,
            GenericFontFamily.SansSerif,
            [sourceName],
            []);
        var plugin = new FontsPlugin(FontsOptions.Default.AddFace(face).WithOffline(true));
        await plugin.ConfigureAsync(new(directory.Root, directory.Root, [plugin], new()), cancellationToken);
        if (plugin.StaticAssets is not [var font, var stylesheet])
        {
            return false;
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(content).AsSpan(0, AssetHashBytes));
        var asset = $"{outputDirectory}/{hash}.woff2";
        var css = Encoding.UTF8.GetString(stylesheet.Bytes);
        ArrayBufferWriter<byte> output = new();
        plugin.WriteHeadExtra(output);
        var head = Encoding.UTF8.GetString(output.WrittenSpan);
        return font.Path.Value == asset
            && font.Bytes.AsSpan().SequenceEqual(content)
            && stylesheet.Path.Value == $"{outputDirectory}/fonts.css"
            && css.Contains($"font-family:\"{label}\"", StringComparison.Ordinal)
            && css.Contains($"url(\"/{asset}\")", StringComparison.Ordinal)
            && head.Contains($"href=\"/{asset}\"", StringComparison.Ordinal) == preload
            && head.Contains("/assets/fonts/fonts.css", StringComparison.Ordinal);
    }
}
