// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using CsCheck;
using NuStreamDocs.Common;

namespace NuStreamDocs.Tests;

/// <summary>Tests for the page-builder rental pool.</summary>
public class PageBuilderPoolTests
{
    /// <summary>Large Capacity used by the test cases.</summary>
    private const int LargeCapacity = 1024;

    /// <summary>Rental Count used by the test cases.</summary>
    private const int RentalCount = 96;

    /// <summary>Initial Capacity used by the test cases.</summary>
    private const int InitialCapacity = 512;

    /// <summary>Disposing a copied rental cannot clear or reissue a writer that another page owns.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void DisposingCopiedRentalKeepsActivePagesIndependent() =>
        Gen.Select(Gen.Byte.Array[1, InitialCapacity], Gen.Bool).Sample(
            static sample =>
            {
                var (content, disposeBeforeRent) = sample;
                var original = PageBuilderPool.Rent();
                var copy = original;
                original.Dispose();
                if (disposeBeforeRent)
                {
                    copy.Dispose();
                }

                using var page = PageBuilderPool.Rent();
                page.Writer.Write(content);
                copy.Dispose();
                using var other = PageBuilderPool.Rent();
                return !ReferenceEquals(page.Writer, other.Writer)
                    && page.Writer.WrittenSpan.SequenceEqual(content)
                    && other.Writer.WrittenCount == 0;
            },
            seed: "0000007mYRGG",
            iter: RentalCount,
            threads: 1);

    /// <summary>Rent + dispose returns the writer to the per-thread slot, so a follow-up rent reuses it.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RentReturnRoundTripReusesWriter()
    {
        using (var rental = PageBuilderPool.Rent(LargeCapacity))
        {
            rental.Writer.Write("hello"u8);
        }

        using var rental2 = PageBuilderPool.Rent(LargeCapacity);
        await Assert.That(rental2.Writer.WrittenCount).IsEqualTo(0);
    }

    /// <summary>Rent without a hint defers to the default capacity overload.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RentWithoutHint()
    {
        using var rental = PageBuilderPool.Rent();
        await Assert.That(rental.Writer).IsNotNull();
    }

    /// <summary>Returning more writers than the pool can hold still leaves a clean writer available.</summary>
    /// <returns>Async test.</returns>
    [Test]
    [NotInParallel]
    public async Task ManyConcurrentRentalsPushToSharedQueue()
    {
        List<PageBuilderRental> rentals = [];
        try
        {
            for (var i = 0; i < RentalCount; i++)
            {
                rentals.Add(PageBuilderPool.Rent(InitialCapacity));
            }

            await Assert.That(rentals.Count).IsEqualTo(RentalCount);
        }
        finally
        {
            foreach (var rental in rentals)
            {
                rental.Dispose();
            }
        }

        using var next = PageBuilderPool.Rent(InitialCapacity);
        await Assert.That(next.Writer.WrittenCount).IsEqualTo(0);
    }

    /// <summary>Rentals served from the cache start with a zero WrittenCount even after the previous user wrote bytes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RentalIsResetBetweenUses()
    {
        using (var first = PageBuilderPool.Rent(InitialCapacity))
        {
            first.Writer.Write("data"u8);
        }

        using var second = PageBuilderPool.Rent(InitialCapacity);
        await Assert.That(second.Writer.WrittenCount).IsEqualTo(0);
    }
}
