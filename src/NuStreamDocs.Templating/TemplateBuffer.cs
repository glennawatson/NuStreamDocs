// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;

namespace NuStreamDocs.Templating;

/// <summary>Appends instructions and transient scope entries without a fixed capacity.</summary>
internal static class TemplateBuffer
{
    /// <summary>Increase in capacity when a template buffer fills.</summary>
    private const int CapacityGrowthFactor = 2;

    /// <summary>Adds an entry, replacing the rented buffer if it fills.</summary>
    /// <typeparam name="T">Entry type.</typeparam>
    /// <param name="buffer">Current rented buffer.</param>
    /// <param name="count">Number of entries, incremented on success.</param>
    /// <param name="entry">Entry to add.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Append<T>(ref T[] buffer, ref int count, in T entry)
    {
        if (count == buffer.Length)
        {
            buffer = Grow(buffer, count);
        }

        buffer[count] = entry;
        count++;
    }

    /// <summary>Replaces a full rented buffer without losing its entries.</summary>
    /// <typeparam name="T">Entry type.</typeparam>
    /// <param name="buffer">Full rented buffer.</param>
    /// <param name="count">Number of entries.</param>
    /// <returns>The larger buffer with the previous entries.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T[] Grow<T>(T[] buffer, int count)
    {
        var pool = ArrayPool<T>.Shared;
        var grown = pool.Rent(checked(count * CapacityGrowthFactor));
        Array.Copy(buffer, grown, count);
        pool.Return(buffer, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
        return grown;
    }
}
