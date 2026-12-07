// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;

namespace NuStreamDocs.Serve.Tests;

/// <summary>Checks the public record contracts used by Serve.</summary>
public class ServeRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>Replacing the ignored segments changes which event paths match and leaves the original policy intact.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CopiedWatchOptionsFilterOnlyTheSelectedPathSegment() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, exact) = sample;
                    var original = WatchAndServeOptions.Default;
                    var ignored = $"cache-{label}";
                    var copy = original with { IgnoredPathSegments = [ignored] };
                    var directory = exact ? ignored : $"{ignored}-suffix";
                    var path = Path.Combine("docs", directory, "page.md");
                    return WatchLoop.ContainsPathSegment(path, copy.IgnoredPathSegments[0]) == exact
                        && !original.IgnoredPathSegments.Contains(ignored, StringComparer.Ordinal)
                        && original.Host == copy.Host && original.Port == copy.Port && original.WatchOutput == copy.WatchOutput;
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
