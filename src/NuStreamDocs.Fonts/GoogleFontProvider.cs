// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Unicode;
using NuStreamDocs.Common;

namespace NuStreamDocs.Fonts;

/// <summary>Resolves a face against the Google Fonts <c>css2</c> API and downloads the referenced woff2 files (filtering to the requested script subsets, since css2 returns them all).</summary>
public sealed class GoogleFontProvider : IFontProvider
{
    /// <summary>Shared instance.</summary>
    public static readonly GoogleFontProvider Instance = new();

    /// <summary>Query prefix before the decoded family name.</summary>
    private const string StylesheetPrefix = "https://fonts.googleapis.com/css2?family=";

    /// <summary>Query key after the weight list.</summary>
    private const string DisplayPrefix = "&display=";

    /// <summary>Length of a style digit and comma.</summary>
    private const int StyleWidth = 2;

    /// <summary>Number of style values when italics are requested.</summary>
    private const int ItalicAxisCount = 2;

    /// <summary>Initializes a new instance of the <see cref="GoogleFontProvider"/> class.</summary>
    private GoogleFontProvider()
    {
    }

    /// <summary>Gets the subset name requesting every available subset.</summary>
    private static ReadOnlySpan<byte> AllSubsets => "all"u8;

    /// <inheritdoc/>
    public async ValueTask<FontResource[]> ResolveAsync(
        FontFace face,
        byte[][] requestedSubsets,
        FontDownloadCache cache,
        DirectoryPath inputRoot,
        bool[]? subsetUsage,
        CancellationToken cancellationToken)
    {
        _ = inputRoot;
        ArgumentNullException.ThrowIfNull(cache);

        var keepAll = requestedSubsets is []
                      || (requestedSubsets is [var only] && only.AsSpan().SequenceEqual(AllSubsets));
        var cssBytes = await cache.GetAsync(BuildStylesheetUrl(face), cancellationToken).ConfigureAwait(false);
        var parsed = Css2StylesheetParser.Parse(cssBytes);
        List<FontResource> resources = [];
        for (var i = 0; i < parsed.Length; i++)
        {
            var entry = parsed[i];
            if (!keepAll && !SubsetWanted(entry.SubsetName, requestedSubsets))
            {
                continue;
            }

            if (subsetUsage is not null && entry.UnicodeRange is [_, ..]
                && !UnicodeRangeMatcher.Overlaps(entry.UnicodeRange, subsetUsage))
            {
                // auto mode: this subset covers nothing the site uses — don't even download it.
                continue;
            }

            var woff2 = await cache.GetAsync(entry.Woff2Url, cancellationToken).ConfigureAwait(false);
            resources.Add(
                new(
                    (byte[])face.FamilyBytes.Clone(),
                    entry.Weight,
                    entry.Style,
                    entry.UnicodeRange,
                    woff2,
                    entry.Woff2Url));
        }

        return [.. resources];
    }

    /// <summary>Builds the <c>css2</c> stylesheet URL for <paramref name="face"/> (all subsets — css2 ignores a <c>subset=</c> param, so filtering happens after parsing).</summary>
    /// <param name="face">The declared face.</param>
    /// <returns>The stylesheet URL.</returns>
    internal static ApiCompatString BuildStylesheetUrl(in FontFace face)
    {
        var family = face.FamilyBytes;
        ArgumentNullException.ThrowIfNull(family);
        var familyLength = FamilyCharacterCount(family);
        var hasItalic = false;
        for (var i = 0; i < face.Styles.Length; i++)
        {
            hasItalic |= face.Styles[i] == FontStyle.Italic;
        }

        var weights = face.Weights;
        Array.Sort(weights);
        var format = NumberFormatInfo.CurrentInfo;
        var axis = hasItalic ? ":ital,wght@" : ":wght@";
        var display = DisplayToken(face.Display);
        var selectors = SelectorLength(weights, hasItalic, format.NegativeSign.Length);
        var length = StylesheetPrefix.Length + familyLength + axis.Length + selectors + DisplayPrefix.Length + display.Length;
        return string.Create(length, (family, familyLength, axis, hasItalic, weights, format, display), static (url, state) =>
        {
            StylesheetPrefix.AsSpan().CopyTo(url);
            var name = url.Slice(StylesheetPrefix.Length, state.familyLength);
            _ = Utf8.ToUtf16(state.family, name, out _, out _);
            name.Replace(' ', '+');
            var remaining = url[(StylesheetPrefix.Length + name.Length)..];
            state.axis.AsSpan().CopyTo(remaining);
            remaining = remaining[state.axis.Length..];
            var written = WriteSelectors(remaining, state.weights, state.hasItalic, state.format);
            DisplayPrefix.AsSpan().CopyTo(remaining[written..]);
            state.display.AsSpan().CopyTo(remaining[(written + DisplayPrefix.Length)..]);
        });
    }

    /// <summary>Counts UTF-16 characters without allocating a decoder fallback for malformed UTF-8.</summary>
    /// <param name="remaining">Family name bytes.</param>
    /// <returns>UTF-16 length after replacement.</returns>
    private static int FamilyCharacterCount(ReadOnlySpan<byte> remaining)
    {
        if (Ascii.IsValid(remaining))
        {
            return remaining.Length;
        }

        const int ChunkCapacity = 256;
        Span<char> scratch = stackalloc char[ChunkCapacity];
        var count = 0;
        OperationStatus status;
        do
        {
            status = Utf8.ToUtf16(remaining, scratch, out var read, out var written);
            count += written;
            remaining = remaining[read..];
        }
        while (status == OperationStatus.DestinationTooSmall);

        return count;
    }

    /// <summary>Counts the characters in the semicolon-delimited weight and style selectors.</summary>
    /// <param name="weights">Weights to include.</param>
    /// <param name="hasItalic">Whether to include both style axes.</param>
    /// <param name="negativeSignLength">Length of the culture's negative sign.</param>
    /// <returns>The selector length.</returns>
    private static int SelectorLength(ReadOnlySpan<int> weights, bool hasItalic, int negativeSignLength)
    {
        var digits = 0;
        foreach (var weight in weights)
        {
            digits += StringCompose.DecimalDigitCount(weight);
            if (weight < 0)
            {
                // DecimalDigitCount counts one character for the invariant sign.
                digits += negativeSignLength - 1;
            }
        }

        var styles = hasItalic ? ItalicAxisCount : 1;
        var items = weights.Length * styles;
        return (digits * styles) + (hasItalic ? items * StyleWidth : 0) + Math.Max(0, items - 1);
    }

    /// <summary>Writes the selectors in CSS2 query order.</summary>
    /// <param name="destination">URL storage, including room for the footer.</param>
    /// <param name="weights">Sorted weights.</param>
    /// <param name="hasItalic">Whether to emit both style values.</param>
    /// <param name="format">Number format to use for weights.</param>
    /// <returns>Characters written, excluding the last semicolon.</returns>
    private static int WriteSelectors(Span<char> destination, ReadOnlySpan<int> weights, bool hasItalic, NumberFormatInfo format)
    {
        var written = 0;
        for (var italic = 0; italic <= (hasItalic ? 1 : 0); italic++)
        {
            foreach (var weight in weights)
            {
                if (hasItalic)
                {
                    destination[written] = (char)('0' + italic);
                    destination[written + 1] = ',';
                    written += StyleWidth;
                }

                _ = weight.TryFormat(destination[written..], out var count, provider: format);
                written += count;
                destination[written] = ';';
                written++;
            }
        }

        // The first character of the footer replaces the last semicolon.
        return Math.Max(0, written - 1);
    }

    /// <summary>Returns whether a parsed block's subset name is one the caller asked for; an unlabeled block is always kept.</summary>
    /// <param name="subsetName">The block's subset name (empty when the stylesheet didn't label it).</param>
    /// <param name="requested">Requested subset names.</param>
    /// <returns><see langword="true"/> when the block should be kept.</returns>
    private static bool SubsetWanted(byte[] subsetName, byte[][] requested)
    {
        if (subsetName.Length is 0)
        {
            return true;
        }

        for (var i = 0; i < requested.Length; i++)
        {
            if (subsetName.AsSpan().SequenceEqual(requested[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Maps a <see cref="FontDisplay"/> to its CSS keyword.</summary>
    /// <param name="display">The display mode.</param>
    /// <returns>The keyword string.</returns>
    private static string DisplayToken(FontDisplay display) => display switch
    {
        FontDisplay.Block => "block",
        FontDisplay.Swap => "swap",
        FontDisplay.Fallback => "fallback",
        FontDisplay.Optional => "optional",
        _ => "auto"
    };
}
