// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Icons.MaterialDesign;

/// <summary>Groups equal-length names by their first and last bytes.</summary>
internal static class MdiNameBucket
{
    /// <summary>Number of first and last byte combinations for each length.</summary>
    internal const int BucketsPerLength = 1 << (LetterBits * 2);

    /// <summary>Five bits distinguish all lowercase ASCII letters.</summary>
    private const int LetterBits = 5;

    /// <summary>Returns the bucket for a nonempty UTF-8 name.</summary>
    /// <param name="name">Icon name.</param>
    /// <returns>Index into the generated bucket table.</returns>
    internal static int Get(ReadOnlySpan<byte> name)
    {
        const int mask = (1 << LetterBits) - 1;
        return (name.Length * BucketsPerLength) + ((name[0] & mask) << LetterBits) + (name[^1] & mask);
    }
}
