// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Html;

namespace NuStreamDocs.Tests;

/// <summary>Tests equality and cleanup at the nested content rental boundary.</summary>
public class NestedContentRentalTests
{
    /// <summary>A copied rental compares equal, but a live child owns different buffers.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task EqualityIdentifiesTheRentedBuffersAndLevel()
    {
        bool sameRental;
        bool differentRental;
        bool equalObject;
        bool rejectsOtherObject;
        bool equalHash;
        using (var parent = NestedContentScratch.Rent())
        {
            using var child = NestedContentScratch.Rent();
            var copy = parent;
            sameRental = parent == copy;
            differentRental = parent != child;
            equalObject = parent.Equals((object)copy);
            rejectsOtherObject = !parent.Equals(null);
            equalHash = parent.GetHashCode() == copy.GetHashCode();
        }

        await Assert.That(sameRental).IsTrue();
        await Assert.That(differentRental).IsTrue();
        await Assert.That(equalObject).IsTrue();
        await Assert.That(rejectsOtherObject).IsTrue();
        await Assert.That(equalHash).IsTrue();
    }

    /// <summary>Disposing a default rental does not release a live nesting level.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task DisposingDefaultRentalLeavesParentLevelOwned()
    {
        var empty = default(NestedContentRental);
        bool childIsIndependent;
        using (var parent = NestedContentScratch.Rent())
        {
            empty.Dispose();
            using var child = NestedContentScratch.Rent();
            childIsIndependent = !ReferenceEquals(parent.Scratch, child.Scratch);
        }

        await Assert.That(childIsIndependent).IsTrue();
        await Assert.That(empty.GetHashCode()).IsEqualTo(0);
    }
}
