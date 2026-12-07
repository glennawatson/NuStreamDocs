// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;

namespace NuStreamDocs.Analytics.Tests;

/// <summary>Checks the public record contracts used by Analytics.</summary>
public class AnalyticsRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>Changing a copied identifier to an equal byte sequence selects a different option value without changing the caller's identifier.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SiteIdentifierCopiesKeepTheirArrayIdentity() =>
        Gen.Select(Gen.Byte.Array[1, MaximumLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (id, ownCopy) = sample;
                    var original = new AnalyticsOptions(AnalyticsProvider.CloudflareWebAnalytics, id);
                    var clone = original with { };
                    var replacement = ownCopy ? (byte[])id.Clone() : id;
                    var edited = clone with { SiteId = replacement };
                    var (provider, captured, script) = edited;
                    return !ReferenceEquals(original, clone)
                        && original == clone
                        && original.GetHashCode() == clone.GetHashCode()
                        && (original == edited) == !ownCopy
                        && provider == original.Provider
                        && ReferenceEquals(captured, replacement)
                        && ReferenceEquals(script, original.ScriptUrl)
                        && ReferenceEquals(original.SiteId, id);
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
