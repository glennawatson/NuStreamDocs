// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;

namespace NuStreamDocs.Common;

/// <summary>Tracks successive rentals of one shared page writer.</summary>
internal sealed class PooledPageWriter
{
    /// <summary>Identifies the rental currently allowed to return this writer.</summary>
    private long _generation;

    /// <summary>Initializes a new instance of the <see cref="PooledPageWriter"/> class.</summary>
    /// <param name="capacity">Initial buffer capacity.</param>
    internal PooledPageWriter(int capacity) => Writer = new(capacity);

    /// <summary>Gets the buffer shared by successive rentals.</summary>
    internal ArrayBufferWriter<byte> Writer { get; }

    /// <summary>Starts a rental after this writer leaves the pool.</summary>
    /// <returns>The rental for this generation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal PageBuilderRental Rent()
    {
        Writer.ResetWrittenCount();
        return new(this, Volatile.Read(ref _generation));
    }

    /// <summary>Returns this writer only on the first disposal of the matching rental.</summary>
    /// <param name="generation">The generation that the disposing rental received.</param>
    internal void Return(long generation)
    {
        if (Interlocked.CompareExchange(ref _generation, unchecked(generation + 1), generation) != generation)
        {
            return;
        }

        Writer.ResetWrittenCount();
        PageBuilderPool.Return(this);
    }
}
