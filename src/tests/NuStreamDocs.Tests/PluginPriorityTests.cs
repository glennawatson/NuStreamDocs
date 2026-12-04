// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Tests;

/// <summary>Tests plugin phase ordering across all priority values.</summary>
public class PluginPriorityTests
{
    /// <summary>The band is the primary key; tiebreak orders plugins in the same band.</summary>
    /// <param name="firstBand">Band of the first priority.</param>
    /// <param name="firstTiebreak">Tiebreak of the first priority.</param>
    /// <param name="secondBand">Band of the second priority.</param>
    /// <param name="secondTiebreak">Tiebreak of the second priority.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments((int)PluginBand.Normal, int.MinValue, (int)PluginBand.Normal, int.MaxValue)]
    [Arguments((int)PluginBand.Normal, int.MaxValue, (int)PluginBand.Normal, int.MinValue)]
    [Arguments(int.MinValue, int.MaxValue, int.MaxValue, int.MinValue)]
    [Arguments((int)PluginBand.Early, int.MaxValue, (int)PluginBand.Late, int.MinValue)]
    [Arguments((int)PluginBand.Normal, 0, (int)PluginBand.Normal, 0)]
    public async Task PriorityOrdering(int firstBand, int firstTiebreak, int secondBand, int secondTiebreak) =>
        await Assert.That(MatchesReference(firstBand, firstTiebreak, secondBand, secondTiebreak)).IsTrue();

    /// <summary>The nongeneric comparison rejects values of an unrelated type.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CannotCompareUnrelatedTypes() =>
        await Assert.That(static () => ((IComparable)PluginPriority.Normal).CompareTo(0)).Throws<ArgumentException>();

    /// <summary>Priority comparisons agree with lexicographic tuple ordering.</summary>
    /// <param name="cancellationToken">Cancellation for the generated cases.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PriorityOrderingMatchesTupleModel(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int, Gen.Int, Gen.Int, Gen.Int, Gen.Bool).Sample(
            sample =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (firstBand, firstTiebreak, secondBand, secondTiebreak, sameBand) = sample;
                return MatchesReference(firstBand, firstTiebreak, sameBand ? firstBand : secondBand, secondTiebreak);
            },
            iter: 256);

    /// <summary>Checks all comparison entry points against tuple ordering.</summary>
    /// <param name="firstBand">Primary key of the first value.</param>
    /// <param name="firstTiebreak">Secondary key of the first value.</param>
    /// <param name="secondBand">Primary key of the second value.</param>
    /// <param name="secondTiebreak">Secondary key of the second value.</param>
    /// <returns>True when all entry points agree with the tuple.</returns>
    private static bool MatchesReference(int firstBand, int firstTiebreak, int secondBand, int secondTiebreak)
    {
        var first = new PluginPriority((PluginBand)firstBand, firstTiebreak);
        var second = new PluginPriority((PluginBand)secondBand, secondTiebreak);
        var expected = Math.Sign((firstBand, firstTiebreak).CompareTo((secondBand, secondTiebreak)));
        return Math.Sign(first.CompareTo(second)) == expected
            && Math.Sign(((IComparable)first).CompareTo(second)) == expected
            && (first < second) == (expected < 0)
            && (first > second) == (expected > 0)
            && (first <= second) == (expected <= 0)
            && (first >= second) == (expected >= 0);
    }
}
