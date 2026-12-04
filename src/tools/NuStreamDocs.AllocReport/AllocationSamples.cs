// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing.Etlx;
using NuStreamDocs.Common;

namespace NuStreamDocs.AllocReport;

/// <summary>Accounts for every allocation tick, including samples that lack a call stack.</summary>
internal sealed class AllocationSamples
{
    /// <summary>Gets the allocation totals by type.</summary>
    internal Dictionary<ApiCompatString, Weight> ByType { get; } = [];

    /// <summary>Gets the allocation totals by type and exact trace stack.</summary>
    internal Dictionary<(ApiCompatString Type, CallStackIndex Stack), Weight> ByStack { get; } = [];

    /// <summary>Gets the sum of the allocation byte weights.</summary>
    internal long TotalBytes { get; private set; }

    /// <summary>Gets the number of allocation ticks.</summary>
    internal long TotalSamples { get; private set; }

    /// <summary>Gets the sum of the allocation byte weights with no call stack.</summary>
    internal long UnattributedBytes { get; private set; }

    /// <summary>Gets the number of allocation ticks with no call stack.</summary>
    internal long UnattributedSamples { get; private set; }

    /// <summary>Records one allocation tick in both aggregations.</summary>
    /// <param name="type">The name of the sampled type.</param>
    /// <param name="stack">The exact trace stack index, or <c>Invalid</c> if no stack was captured.</param>
    /// <param name="bytes">The byte weight of the sample.</param>
    internal void Add(ApiCompatString type, CallStackIndex stack, long bytes)
    {
        ref var byType = ref CollectionsMarshal.GetValueRefOrAddDefault(ByType, type, out _);
        byType.Bytes += bytes;
        byType.Samples++;

        ref var byStack = ref CollectionsMarshal.GetValueRefOrAddDefault(ByStack, (type, stack), out _);
        byStack.Bytes += bytes;
        byStack.Samples++;

        TotalBytes += bytes;
        TotalSamples++;
        if (stack is not CallStackIndex.Invalid)
        {
            return;
        }

        UnattributedBytes += bytes;
        UnattributedSamples++;
    }

    /// <summary>Allocation tick totals for a type or a type and stack pair.</summary>
    internal record struct Weight
    {
        /// <summary>Gets or sets the sum of byte weights.</summary>
        internal long Bytes { get; set; }

        /// <summary>Gets or sets the number of allocation ticks.</summary>
        internal long Samples { get; set; }
    }
}
