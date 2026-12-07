// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Fonts.Tests;

/// <summary>Coverage for <see cref="GoogleFontProvider"/> (offline, fixture-fed).</summary>
public class GoogleFontProviderTests
{
    /// <summary>Expected bold weight in the fixture.</summary>
    private const int BoldWeight = 700;

    /// <summary>Expected normal weight in the fixture.</summary>
    private const int NormalWeight = 400;

    /// <summary>Stable generated input seed.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Gets the expected family.</summary>
    private static ReadOnlySpan<byte> FamilyBytes => "Source Sans 3"u8;

    /// <summary>Gets a stylesheet with Latin and Cyrillic subsets.</summary>
    private static ReadOnlySpan<byte> GoogleCss => """
                                     /* cyrillic */
                                     @font-face {
                                       font-family: 'Source Sans 3';
                                       font-style: normal;
                                       font-weight: 400;
                                       src: url(https://fonts.gstatic.com/s/sourcesans3/v18/cyr.woff2) format('woff2');
                                       unicode-range: U+0400-045F;
                                     }
                                     /* latin */
                                     @font-face {
                                       font-family: 'Source Sans 3';
                                       font-style: normal;
                                       font-weight: 400;
                                       src: url(https://fonts.gstatic.com/s/sourcesans3/v18/lat.woff2) format('woff2');
                                       unicode-range: U+0000-00FF;
                                     }
                                     """u8;

    /// <summary>The css2 URL encodes the family with <c>+</c>, the (sorted) weight list, and the display token — and carries no <c>subset=</c> param (css2 ignores it).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildsCss2Url()
    {
        var face = FontsOptions.Default.AddGoogleFont(FamilyBytes, BoldWeight, NormalWeight).Faces[0];
        var url = (string)GoogleFontProvider.BuildStylesheetUrl(face);
        await Assert.That(url)
            .IsEqualTo("https://fonts.googleapis.com/css2?family=Source+Sans+3:wght@400;700&display=swap");
        await Assert.That(url).DoesNotContain("subset=");
    }

    /// <summary>Generated URLs agree with the decoder and formatted weight-list model.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void GeneratedStylesheetUrlsMatchCss2Model()
    {
        const int MaxFamilyBytes = 64;
        const int MaxWeights = 8;
        const int Samples = 192;
        var weights = Gen.OneOf(Gen.Int, Gen.Const(int.MinValue), Gen.Const(int.MaxValue), Gen.Const(0));
        Gen.Select(Gen.Byte.Array[0, MaxFamilyBytes], weights.Array[0, MaxWeights], Gen.Bool, Gen.Bool).Sample(
            VerifyUrl,
            seed: Seed,
            iter: Samples,
            threads: 1);
    }

    /// <summary>Checks that a supplementary character crossing the scratch boundary is not split.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task LongMalformedNameMatchesUtf8Replacement()
    {
        const int PrefixCharacters = 255;
        byte[] family = [.. Encoding.UTF8.GetBytes(new string('x', PrefixCharacters)), .. "🌏 "u8, 0xf0, 0x9f];
        await Assert.That(VerifyUrl(family, [NormalWeight], false, false)).IsTrue();
    }

    /// <summary>Resolving keeps only the requested subset's blocks (css2 returns all of them) and downloads just those woff2 files.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ResolvesAndFiltersBySubset()
    {
        using TempDir dir = new();
        var cache = new FontDownloadCache(dir.Root, true);
        var face = FontsOptions.Default.AddGoogleFont(FamilyBytes, NormalWeight).Faces[0];

        await File.WriteAllBytesAsync(
            cache.CacheFilePath(GoogleFontProvider.BuildStylesheetUrl(face)),
            GoogleCss.ToArray());
        byte[] latinBytes = [10, 20, 30];
        await File.WriteAllBytesAsync(
            cache.CacheFilePath("https://fonts.gstatic.com/s/sourcesans3/v18/lat.woff2"),
            latinBytes);

        // Request Latin and Greek: the Cyrillic block is not present in the cache and must be skipped.
        var resources = await GoogleFontProvider.Instance.ResolveAsync(
            face,
            [[.. "greek"u8], [.. "latin"u8]],
            cache,
            default,
            null,
            CancellationToken.None);
        await Assert.That(resources.Length).IsEqualTo(1);
        await Assert.That(resources[0].Weight).IsEqualTo(NormalWeight);
        await Assert.That(resources[0].Woff2Bytes.SequenceEqual(latinBytes)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(resources[0].FamilyBytes)).IsEqualTo("Source Sans 3");
    }

    /// <summary>With a usage bitset (the <c>auto</c> path), a subset covering nothing the site uses is dropped <em>before</em> its woff2 is fetched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AutoUsageFilterSkipsUnusedSubsetWithoutDownloading()
    {
        using TempDir dir = new();
        var cache = new FontDownloadCache(dir.Root, true);
        var face = FontsOptions.Default.AddGoogleFont(FamilyBytes, NormalWeight).Faces[0];

        await File.WriteAllBytesAsync(
            cache.CacheFilePath(GoogleFontProvider.BuildStylesheetUrl(face)),
            GoogleCss.ToArray());
        byte[] latinBytes = [11, 22, 33];

        // Only the latin woff2 is in the cache. If the resolver tried to fetch cyr.woff2, it would throw (offline miss).
        await File.WriteAllBytesAsync(
            cache.CacheFilePath("https://fonts.gstatic.com/s/sourcesans3/v18/lat.woff2"),
            latinBytes);

        var asciiOnly = UnicodeRangeMatcher.NewSeenBlocks();
        var resources = await GoogleFontProvider.Instance.ResolveAsync(
            face,
            [[.. "all"u8]],
            cache,
            default,
            asciiOnly,
            CancellationToken.None);
        await Assert.That(resources.Length).IsEqualTo(1);
        await Assert.That(resources[0].Woff2Bytes.SequenceEqual(latinBytes)).IsTrue();
    }

    /// <summary>Italic families request both italic-axis values with the configured display policy.</summary>
    /// <param name="display">Font display policy.</param>
    /// <param name="expected">CSS2 display token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(FontDisplay.Auto, "auto")]
    [Arguments(FontDisplay.Block, "block")]
    [Arguments(FontDisplay.Fallback, "fallback")]
    [Arguments(FontDisplay.Optional, "optional")]
    public async Task BuildsItalicAxisAndDisplayQuery(FontDisplay display, string expected)
    {
        var face = FontsOptions.Default.AddGoogleFont(FamilyBytes).WithDisplay(display).Faces[0] with { Styles = [FontStyle.Normal, FontStyle.Italic] };
        var url = GoogleFontProvider.BuildStylesheetUrl(face);
        await Assert.That(url.Value).EndsWith($":ital,wght@0,400;1,400&display={expected}");
    }

    /// <summary>Unlabeled faces are kept even when a subset or usage filter was requested.</summary>
    /// <param name="all">Whether an empty request keeps all subsets.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task UnlabeledFacesSurviveSubsetFilters(bool all, CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        var cache = new FontDownloadCache(dir.Root, true);
        var face = FontsOptions.Default.AddGoogleFont(FamilyBytes).Faces[0];
        const string Resource = "https://example.test/unspecified.woff2";
        const string Css = $$"""@font-face { src:url('{{Resource}}'); }""";
        await File.WriteAllTextAsync(cache.CacheFilePath(GoogleFontProvider.BuildStylesheetUrl(face)), Css, cancellationToken);
        byte[] font = [8];
        await File.WriteAllBytesAsync(cache.CacheFilePath(Resource), font, cancellationToken);
        byte[][] requested = all ? [] : ["greek"u8.ToArray(), "cyrillic"u8.ToArray()];

        var resources = await GoogleFontProvider.Instance.ResolveAsync(
            face,
            requested,
            cache,
            default,
            UnicodeRangeMatcher.NewSeenBlocks(),
            cancellationToken);
        await Assert.That(resources.Length).IsEqualTo(1);
        await Assert.That(resources[0].Woff2Bytes.SequenceEqual(font)).IsTrue();
    }

    /// <summary>Compares the exact URL, including the old in-place weight ordering.</summary>
    /// <param name="family">Arbitrary UTF-8 bytes, including malformed sequences.</param>
    /// <param name="weights">Unsorted weight values.</param>
    /// <param name="italic">Whether to request both style axes.</param>
    /// <param name="signless">Whether a negative number has an empty sign.</param>
    /// <returns>Whether the URL and mutated weights match the model.</returns>
    private static bool VerifyUrl(byte[] family, int[] weights, bool italic, bool signless)
    {
        int[] sorted = [.. weights];
        Array.Sort(sorted);
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NegativeSign = signless ? string.Empty : "minus";
        var numbers = Array.ConvertAll(sorted, weight => weight.ToString(culture));
        var selectors = string.Join(';', numbers);
        if (italic)
        {
            string[] bothStyles = [.. Array.ConvertAll(numbers, static weight => $"0,{weight}"), .. Array.ConvertAll(numbers, static weight => $"1,{weight}")];
            selectors = string.Join(';', bothStyles);
        }

        var name = Encoding.UTF8.GetString(family).Replace(' ', '+');
        var expected = $"https://fonts.googleapis.com/css2?family={name}{(italic ? ":ital,wght@" : ":wght@")}{selectors}&display=swap";
        var face = FontsOptions.Default.AddGoogleFont(FamilyBytes).Faces[0] with
        {
            FamilyBytes = family,
            Weights = weights,
            Styles = italic ? [FontStyle.Italic] : [],
        };
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            return GoogleFontProvider.BuildStylesheetUrl(face).Value == expected && weights.AsSpan().SequenceEqual(sorted);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
