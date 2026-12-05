// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;

namespace NuStreamDocs.Search.Lunr.Tests;

/// <summary>Checks the public record contracts used by Search.Lunr.</summary>
public class SearchLunrRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>A generated stopword append and clear leave the original collection intact and do not retain a mutable span.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AppendingStopwordsPreservesOldOptionsAndOwnsSpans() =>
        Gen.Select(Gen.Byte.Array[1, MaximumLength], Gen.Byte.Array[1, MaximumLength])
            .Sample(
                static sample =>
                {
                    var (first, second) = sample;
                    var initial = LunrOptions.Default.WithExtraStopwords(first);
                    var appended = initial.AddExtraStopwords(second.AsSpan());
                    var cleared = appended.ClearExtraStopwords();
                    var before = second[0];
                    second[0] ^= byte.MaxValue;
                    return initial.ExtraStopwords.Length == 1 && appended.ExtraStopwords.Length == 2
                        && ReferenceEquals(initial.ExtraStopwords[0], appended.ExtraStopwords[0])
                        && appended.ExtraStopwords[1][0] == before && cleared.ExtraStopwords.Length == 0;
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
