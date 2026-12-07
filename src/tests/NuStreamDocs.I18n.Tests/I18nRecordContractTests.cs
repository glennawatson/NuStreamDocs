// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;

namespace NuStreamDocs.I18n.Tests;

/// <summary>Checks the public record contracts used by I18n.</summary>
public class I18nRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>Locale replacement is case-insensitive, owns the supplied display bytes and leaves earlier options untouched.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ReplacingALocaleKeepsThePreviousDisplayName() =>
        Gen.Select(Gen.Byte.Array[1, MaximumLength], Gen.Byte.Array[1, MaximumLength])
            .Sample(
                static sample =>
                {
                    var (first, second) = sample;
                    var earlier = I18nOptions.Default.AddLocale("de", first);
                    var replacement = earlier.AddLocale("DE", second);
                    var (code, bytes) = replacement.Locales[^1];
                    var (_, oldBytes) = earlier.Locales[^1];
                    return code == "DE" && replacement.Locales.Length == earlier.Locales.Length
                        && bytes.AsSpan().SequenceEqual(second) && !ReferenceEquals(bytes, second)
                        && oldBytes.AsSpan().SequenceEqual(first) && !ReferenceEquals(bytes, oldBytes);
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
