// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;

namespace NuStreamDocs.MarkdownExtensions.AttrList.Bytes;

/// <summary>Provides a destination for a stage that has found a rewrite.</summary>
/// <param name="destination">Caller-owned destination, or null when the result is needed by another stage.</param>
internal ref struct AttrListStageOutput(IBufferWriter<byte>? destination)
{
    /// <summary>The rental owned by this stage slot, if it has written any bytes.</summary>
    private PageBuilderRental _rental;

    /// <summary>Gets the result of a stage written to an intermediate buffer.</summary>
    internal readonly ReadOnlySpan<byte> WrittenSpan => _rental.Writer.WrittenSpan;

    /// <summary>Gets the writer for a successful match.</summary>
    /// <param name="capacity">Size hint for an intermediate result.</param>
    /// <returns>The output sink for this stage.</returns>
    internal IBufferWriter<byte> GetWriter(int capacity)
    {
        if (destination is not null)
        {
            return destination;
        }

        if (_rental.Writer is null)
        {
            _rental = PageBuilderPool.Rent(capacity);
        }

        return _rental.Writer;
    }

    /// <summary>Discards the abandoned intermediate output before starting another stage.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly void Reset() => _rental.Writer?.ResetWrittenCount();

    /// <summary>Exchanges the intermediate writers without changing the slots' destinations.</summary>
    /// <param name="other">Stage slot exchanging writer ownership with this one.</param>
    internal void SwapRental(ref AttrListStageOutput other) => (_rental, other._rental) = (other._rental, _rental);

    /// <summary>Returns the intermediate writer without touching the caller's destination.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly void Dispose() => _rental.Dispose();
}
