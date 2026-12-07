// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;

namespace NuStreamDocs.Common;

/// <summary>Disposable rental of a pooled <see cref="ArrayBufferWriter{T}"/> of UTF-8 bytes. Write through <see cref="Writer"/>; the writer is reset and returned to the pool on dispose.</summary>
[System.Diagnostics.DebuggerDisplay("PageBuilderRental: {Writer}")]
public readonly struct PageBuilderRental : IDisposable, IEquatable<PageBuilderRental>
{
    /// <summary>Shared ownership state for this writer and its copies.</summary>
    private readonly PooledPageWriter? _entry;

    /// <summary>Identifies this rental even after its writer is rented again.</summary>
    private readonly long _generation;

    /// <summary>Initializes a new instance of the <see cref="PageBuilderRental"/> struct.</summary>
    /// <param name="writer">The pooled writer this rental owns until dispose.</param>
    /// <param name="generation">Generation assigned when the writer left the pool.</param>
    internal PageBuilderRental(PooledPageWriter writer, long generation)
    {
        _entry = writer;
        _generation = generation;
    }

    /// <summary>Gets the rented UTF-8 buffer writer.</summary>
    public ArrayBufferWriter<byte> Writer => (_entry?.Writer)!;

    /// <summary>Equality compares the rented writer reference.</summary>
    /// <param name="left">Left side.</param>
    /// <param name="right">Right side.</param>
    /// <returns>True when both rentals own the same writer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator ==(in PageBuilderRental left, in PageBuilderRental right) => left.Equals(right);

    /// <summary>Inequality compares the rented writer reference.</summary>
    /// <param name="left">Left side.</param>
    /// <param name="right">Right side.</param>
    /// <returns>True when the rentals own different writers.</returns>
    public static bool operator !=(in PageBuilderRental left, in PageBuilderRental right) => !left.Equals(right);

    /// <summary>Returns the writer once, even when copies of the rental are disposed.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _entry?.Return(_generation);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Equals(PageBuilderRental other) => ReferenceEquals(_entry, other._entry);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is PageBuilderRental other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => Writer is null ? 0 : RuntimeHelpers.GetHashCode(Writer);
}
