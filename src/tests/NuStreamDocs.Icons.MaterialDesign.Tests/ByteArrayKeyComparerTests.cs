// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Icons.MaterialDesign.Tests;

/// <summary>Tests byte-key identity and the ownership of keys created for alternate lookup.</summary>
public class ByteArrayKeyComparerTests
{
    /// <summary>Gets the icon name used to compare keys with shared content.</summary>
    private static ReadOnlySpan<byte> NameBytes => "example"u8;

    /// <summary>Array keys use ordinal byte equality, and absent keys do not compare equal to real keys.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Equals_UsesByteContentAndHandlesAbsentArrays()
    {
        var comparer = ByteArrayKeyComparer.Instance;
        byte[] name = [.. NameBytes];
        byte[]? absent = null;

        await Assert.That(comparer.Equals(absent, absent)).IsTrue();
        await Assert.That(comparer.Equals(absent, name)).IsFalse();
        await Assert.That(comparer.Equals(name, absent)).IsFalse();
        await Assert.That(comparer.Equals(name, NameBytes.ToArray())).IsTrue();
        await Assert.That(comparer.Equals(NameBytes, absent)).IsFalse();
    }

    /// <summary>Keys created from borrowed spans remain stable after the caller changes the original buffer.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Create_CopiesTheBorrowedName()
    {
        var comparer = ByteArrayKeyComparer.Instance;
        byte[] source = [.. NameBytes];
        var created = comparer.Create(source);
        source[0] = (byte)'X';

        await Assert.That(comparer.Equals(NameBytes, created)).IsTrue();
        await Assert.That(comparer.Equals(source, created)).IsFalse();
    }
}
