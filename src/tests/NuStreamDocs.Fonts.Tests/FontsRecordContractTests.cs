// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Fonts.Tests;

/// <summary>Checks the public record contracts used by Fonts.</summary>
public class FontsRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>Each resource's style, weight, subset and asset path survive projection into the emitted stylesheet.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ResolvedFontFilesBecomeTheExpectedCssDescriptors() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength], Gen.Int[1, MaximumLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (name, weight, italic) = sample;
                    var family = Encoding.UTF8.GetBytes(name);
                    var asset = $"assets/{name}.woff2";
                    var style = italic ? FontStyle.Italic : FontStyle.Normal;
                    var file = new FontResource(family, weight, style, italic ? "U+20-7E"u8.ToArray() : [], [], asset);
                    var resource = new FontCssWriter.ResourceCss(file.Weight, file.Style, file.UnicodeRange, Encoding.UTF8.GetBytes(asset));
                    var face = new FontCssWriter.FaceCss(family, file.FamilyBytes, FontDisplay.Swap, GenericFontFamily.SansSerif, [], null, [resource]);
                    ArrayBufferWriter<byte> output = new();
                    FontCssWriter.Write([face], output);
                    var css = Encoding.UTF8.GetString(output.WrittenSpan);
                    return css.Contains($"font-family:\"{name}\";font-style:{(italic ? "italic" : "normal")};font-weight:{weight};", StringComparison.Ordinal)
                        && css.Contains($"font-display:swap;src:url(\"/{asset}\")", StringComparison.Ordinal)
                        && css.Contains("unicode-range:U+20-7E", StringComparison.Ordinal) == italic;
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
