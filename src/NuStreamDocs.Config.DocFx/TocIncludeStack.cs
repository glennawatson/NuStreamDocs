// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;

namespace NuStreamDocs.Config.DocFx;

/// <summary>Tracks the files currently being read along one TOC include path.</summary>
internal ref struct TocIncludeStack
{
    /// <summary>Room reserved when the root first includes another file.</summary>
    private const int InitialCapacity = 8;

    /// <summary>Buffer growth factor for deep include chains.</summary>
    private const int GrowthFactor = 2;

    /// <summary>Root file, which does not need a rented buffer.</summary>
    private FilePath _root;

    /// <summary>Rented active path storage for a deep include chain.</summary>
    private FilePath[]? _overflow;

    /// <summary>Number of non-root files on the current path.</summary>
    private int _count;

    /// <summary>Compares canonical path spellings using the platform's normal case convention.</summary>
    /// <param name="first">First file path.</param>
    /// <param name="second">Second file path.</param>
    /// <param name="ignoreCase">Whether ASCII and Unicode case differences are ignored.</param>
    /// <returns>True when the path spellings match.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool PathsMatch(FilePath first, FilePath second, bool ignoreCase) =>
        string.Equals(first.Value, second.Value, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>Enters a file only if it is not already on the current include path.</summary>
    /// <param name="path">Canonical absolute path of the file.</param>
    /// <returns>True when the file has been entered.</returns>
    internal bool TryEnter(FilePath path)
    {
        if (_root.IsEmpty)
        {
            _root = path;
            return true;
        }

        var ignoreCase = OperatingSystem.IsWindows();
        if (PathsMatch(_root, path, ignoreCase))
        {
            return false;
        }

        var active = _overflow ??= ArrayPool<FilePath>.Shared.Rent(InitialCapacity);
        for (var i = 0; i < _count; i++)
        {
            if (PathsMatch(active[i], path, ignoreCase))
            {
                return false;
            }
        }

        if (_count == active.Length)
        {
            var next = ArrayPool<FilePath>.Shared.Rent(checked(active.Length * GrowthFactor));
            active.AsSpan().CopyTo(next);
            ArrayPool<FilePath>.Shared.Return(active, true);
            _overflow = next;
            active = next;
        }

        active[_count] = path;
        _count++;
        return true;
    }

    /// <summary>Leaves the most recently entered file.</summary>
    internal void Leave()
    {
        if (_count is 0)
        {
            _root = default;
            return;
        }

        _count--;
        _overflow![_count] = default;
    }

    /// <summary>Returns any storage rented by the traversal.</summary>
    internal void Dispose()
    {
        if (_overflow is not null)
        {
            ArrayPool<FilePath>.Shared.Return(_overflow, true);
        }
    }
}
