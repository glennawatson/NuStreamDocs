// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.LinkValidator;

/// <summary>Tracks the canonical targets already reported while validating one page.</summary>
/// <param name="linkCount">Number of links or assets on the page.</param>
internal ref struct ReportedLinkTargets(int linkCount)
{
    /// <summary>Largest initial reservation for a page, regardless of its total reference count.</summary>
    private const int InitialCapacityLimit = 200;

    /// <summary>Limits per-worker retention to the capacity used for typical pages.</summary>
    private const int RetainedCapacityLimit = 256;

    /// <summary>One cleared set for reuse by the next page on this worker.</summary>
    [ThreadStatic]
    private static HashSet<byte[]>? _available;

    /// <summary>The set rented by this page, if it reported a target.</summary>
    private HashSet<byte[]>? _targets;

    /// <summary>Records the canonical bytes of a diagnostic target.</summary>
    /// <param name="target">Target to record.</param>
    /// <returns>True if this page has not reported the target before.</returns>
    internal bool Add(scoped ReadOnlySpan<byte> target)
    {
        _targets ??= Rent(linkCount);
        return _targets.GetAlternateLookup<ReadOnlySpan<byte>>().Add(target);
    }

    /// <summary>Releases the page's diagnostic tracking storage.</summary>
    internal void Return()
    {
        var targets = _targets;
        _targets = null;
        if (targets is null || targets.Capacity > RetainedCapacityLimit || _available is not null)
        {
            return;
        }

        targets.Clear();
        _available = targets;
    }

    /// <summary>Obtains an empty set sized for the page's diagnostics.</summary>
    /// <param name="linkCount">Number of links or assets on the page.</param>
    /// <returns>An empty set owned by the caller.</returns>
    private static HashSet<byte[]> Rent(int linkCount)
    {
        var capacity = Math.Min(linkCount, InitialCapacityLimit);
        var targets = _available;
        if (targets is null)
        {
            return [with(capacity, ByteArrayComparer.Instance)];
        }

        _available = null;
        _ = targets.EnsureCapacity(capacity);
        return targets;
    }
}
