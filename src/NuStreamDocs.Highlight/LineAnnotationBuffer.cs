// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NuStreamDocs.Highlight;

/// <summary>Holds a fence's annotations until that fence has been emitted.</summary>
/// <param name="inline">Caller-owned storage for short fences.</param>
internal ref struct LineAnnotationBuffer(Span<LineAnnotation> inline)
{
    /// <summary>Number of one-byte annotations held in bounded stack storage.</summary>
    internal const int InlineCapacity = 128;

    /// <summary>Writable storage for the current fence.</summary>
    private Span<LineAnnotation> _storage = inline;

    /// <summary>Storage rented for larger fences.</summary>
    private byte[]? _rental;

    /// <summary>Number of entries in the current fence.</summary>
    private int _length;

    /// <summary>Gets the zero-based source line of the first directive.</summary>
    internal int FirstLineIndex { readonly get; private set; }

    /// <summary>Gets annotations from the first directive onward, or an empty span when none were found.</summary>
    internal readonly ReadOnlySpan<LineAnnotation> Written => _storage[.._length];

    /// <summary>Provides storage when the scanner finds the first directive in the fence.</summary>
    /// <param name="firstLineIndex">Zero-based source line of the first directive.</param>
    /// <param name="lineCount">Lines from that directive through the end of the fence.</param>
    /// <returns>Uninitialized entries for the scanner to populate.</returns>
    internal Span<LineAnnotation> Begin(int firstLineIndex, int lineCount)
    {
        if (lineCount > _storage.Length)
        {
            // Reuse the same byte pool as the other renderers instead of opening a pool per metadata type.
            _rental = ArrayPool<byte>.Shared.Rent(checked(lineCount * Unsafe.SizeOf<LineAnnotation>()));
            _storage = MemoryMarshal.Cast<byte, LineAnnotation>(_rental.AsSpan());
        }

        FirstLineIndex = firstLineIndex;
        _length = lineCount;
        return _storage[..lineCount];
    }

    /// <summary>Releases the fence's annotation storage.</summary>
    internal void Dispose()
    {
        if (_rental is not null)
        {
            ArrayPool<byte>.Shared.Return(_rental);
            _rental = null;
        }

        _storage = [];
        _length = 0;
        FirstLineIndex = 0;
    }
}
