// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using CsCheck;

namespace NuStreamDocs.LinkValidator.Tests;

/// <summary>Checks page-local ownership of duplicate tracking.</summary>
public class ReportedLinkTargetsTests
{
    /// <summary>Largest generated key to encourage repeats.</summary>
    private const int MaximumKey = 160;

    /// <summary>Enough distinct targets to grow beyond the worker's reusable capacity.</summary>
    private const int DensePageSize = 400;

    /// <summary>Generated keys are compared by content even when the caller reuses the same buffer.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ReusedKeyBufferMatchesAnIndependentSet() =>
        Gen.Int[0, MaximumKey].Array[0, DensePageSize].Sample(MatchesReferenceSet, iter: 128);

    /// <summary>Two active pages can each report the same target, even after a dense page grows past the reusable capacity.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task OverlappingPagesKeepSeparateTargets()
    {
        var densePage = new int[DensePageSize];
        for (var i = 0; i < densePage.Length; i++)
        {
            densePage[i] = i;
        }

        await Assert.That(MatchesReferenceSet(densePage)).IsTrue();
    }

    /// <summary>Compares page-scoped byte keys with independent integer keys.</summary>
    /// <param name="input">Diagnostic keys for each of two pages.</param>
    /// <returns>True if both pages report exactly the first occurrence of each key.</returns>
    private static bool MatchesReferenceSet(int[] input)
    {
        ReportedLinkTargets first = new(input.Length);
        ReportedLinkTargets second = new(input.Length);
        Span<byte> bytes = stackalloc byte[sizeof(int)];
        try
        {
            var expected = new HashSet<int>(input.Length);
            foreach (var item in input)
            {
                BinaryPrimitives.WriteInt32LittleEndian(bytes, item);
                var added = expected.Add(item);
                if (first.Add(bytes) != added || second.Add(bytes) != added)
                {
                    return false;
                }
            }
        }
        finally
        {
            second.Return();
            first.Return();
        }

        ReportedLinkTargets next = new(input.Length);
        try
        {
            if (input is [])
            {
                return true;
            }

            BinaryPrimitives.WriteInt32LittleEndian(bytes, input[0]);
            return next.Add(bytes);
        }
        finally
        {
            next.Return();
        }
    }
}
