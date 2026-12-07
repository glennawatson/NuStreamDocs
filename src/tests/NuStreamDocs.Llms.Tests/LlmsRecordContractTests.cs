// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;

namespace NuStreamDocs.Llms.Tests;

/// <summary>Checks the public record contracts used by Llms.</summary>
public class LlmsRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>Array and span overloads agree on their initial bytes, but only the array overload retains the caller's buffer.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SummaryOverloadsRespectCallerOwnership() =>
        Gen.Select(Gen.Byte.Array[1, MaximumLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (summary, headLink) = sample;
                    var options = LlmsOptions.Default.WithEmitHeadLink(headLink);
                    var retained = options.WithSiteSummary(summary);
                    var owned = options.WithSiteSummary(summary.AsSpan());
                    var first = summary[0];
                    summary[0] ^= byte.MaxValue;
                    return ReferenceEquals(retained.SiteSummary, summary) && retained.SiteSummary[0] != first
                        && owned.SiteSummary[0] == first && owned.EmitHeadLink == headLink && options.SiteSummary.Length == 0;
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
