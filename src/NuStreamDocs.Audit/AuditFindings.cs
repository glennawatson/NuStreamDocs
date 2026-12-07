// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;

namespace NuStreamDocs.Audit;

/// <summary>Collects a page's findings until the exact size of the returned array is known.</summary>
internal ref struct AuditFindings
{
    /// <summary>Minimum capacity of the first rental.</summary>
    private const int InitialCapacity = 16;

    /// <summary>Storage rented only when a rule fires.</summary>
    private AuditDiagnostic[]? _buffer;

    /// <summary>Number of populated slots.</summary>
    private int _count;

    /// <summary>Appends one finding in lint order.</summary>
    /// <param name="finding">Finding to append.</param>
    internal void Add(AuditDiagnostic finding)
    {
        if (_buffer is null)
        {
            _buffer = ArrayPool<AuditDiagnostic>.Shared.Rent(InitialCapacity);
        }
        else if (_count == _buffer.Length)
        {
            var larger = ArrayPool<AuditDiagnostic>.Shared.Rent(checked(_count + 1));
            _buffer.CopyTo(larger, 0);
            ArrayPool<AuditDiagnostic>.Shared.Return(_buffer, clearArray: true);
            _buffer = larger;
        }

        _buffer[_count] = finding;
        _count++;
    }

    /// <summary>Copies the findings into an array owned by the caller.</summary>
    /// <returns>The findings, or the shared empty array.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly AuditDiagnostic[] ToArray() => _buffer.AsSpan(0, _count).ToArray();

    /// <summary>Releases storage without retaining references to the page.</summary>
    internal void Dispose()
    {
        if (_buffer is null)
        {
            return;
        }

        ArrayPool<AuditDiagnostic>.Shared.Return(_buffer, clearArray: true);
        _buffer = null;
        _count = 0;
    }
}
