// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;

namespace NuStreamDocs.Theme.Material.Tests;

/// <summary>Checks the public record contracts used by Theme.Material.</summary>
public class ThemeMaterialRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>The copied asset mode selects the CDN or embedded root without keeping a mutable span from the caller.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AssetModeSelectsItsOwnRootAndWritePolicy() =>
        Gen.Select(Gen.Byte.Array[1, MaximumLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (root, useCdn) = sample;
                    var defaults = MaterialThemeOptions.Default;
                    var configured = defaults.WithCdnRoot(root.AsSpan());
                    var selected = configured with { AssetSource = useCdn ? MaterialAssetSource.Cdn : MaterialAssetSource.Embedded };
                    var first = root[0];
                    root[0] ^= byte.MaxValue;
                    return selected.CdnRoot[0] == first && defaults.CdnRoot.Length == 0
                        && selected.ResolveAssetRoot().SequenceEqual(useCdn ? configured.CdnRoot : defaults.EmbeddedAssetRoot)
                        && selected.WriteEmbeddedAssets == !useCdn;
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
