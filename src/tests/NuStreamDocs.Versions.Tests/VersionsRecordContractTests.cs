// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;

namespace NuStreamDocs.Versions.Tests;

/// <summary>Checks the public record contracts used by Versions.</summary>
public class VersionsRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>Projecting a version to its public entry keeps its aliases and title without changing the original release.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void LatestAliasesSurviveThePublishedEntryProjection() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength], Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength])
            .Sample(
                static sample =>
                {
                    var (version, title) = sample;
                    var options = VersionOptions.Latest(version, title);
                    options.Validate();
                    var entry = options.ToEntry();
                    var renamed = options with { Title = $"{title}-docs" };
                    return entry.Version == version && entry.Title == title && ReferenceEquals(entry.Aliases, options.Aliases)
                        && entry.Aliases.Length == 1 && entry.Aliases[0].AsSpan().SequenceEqual("latest"u8)
                        && renamed.ToEntry().Title != entry.Title && options.Title == title;
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
