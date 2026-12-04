// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;

namespace NuStreamDocs.Tests;

/// <summary>Collects output without exposing the contiguous backing writer to the code under test.</summary>
/// <param name="buffer">The backing writer.</param>
internal sealed class ForwardingByteWriter(ArrayBufferWriter<byte> buffer) : IBufferWriter<byte>
{
    /// <summary>Gets the collected bytes.</summary>
    internal ReadOnlySpan<byte> WrittenSpan => buffer.WrittenSpan;

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance(int count) => buffer.Advance(count);

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Memory<byte> GetMemory(int sizeHint) => buffer.GetMemory(sizeHint);

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Span<byte> GetSpan(int sizeHint) => buffer.GetSpan(sizeHint);
}
