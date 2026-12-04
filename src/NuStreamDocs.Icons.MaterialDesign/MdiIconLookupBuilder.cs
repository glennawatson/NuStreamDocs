// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Icons.MaterialDesign;

/// <summary>Builder for assembling an <see cref="MdiIconLookup"/> from <c>(name, svg)</c> pairs.</summary>
[System.Diagnostics.DebuggerDisplay("MdiIconLookupBuilder: {_blob}")]
public sealed class MdiIconLookupBuilder
{
    /// <summary>Accumulated SVG bytes.</summary>
    private readonly List<byte> _blob = [];

    /// <summary>Per-icon name to slice mapping.</summary>
    private Dictionary<byte[], (int Offset, int Length)> _entries = [with(ByteArrayKeyComparer.Instance)];

    /// <summary>Whether a published lookup uses the current slice mapping.</summary>
    private bool _entriesShared;

    /// <summary>Adds an icon to the lookup.</summary>
    /// <param name="name">UTF-8 icon name (no <c>material-</c> prefix).</param>
    /// <param name="svg">UTF-8 SVG bytes inlined verbatim on resolve.</param>
    /// <returns>This builder for chaining.</returns>
    public MdiIconLookupBuilder Add(ReadOnlySpan<byte> name, ReadOnlySpan<byte> svg)
    {
        // A published index must continue to address only the paths in its own blob.
        if (_entriesShared)
        {
            _entries = new(_entries, ByteArrayKeyComparer.Instance);
            _entriesShared = false;
        }

        var nameKey = name.ToArray();
        var offset = _blob.Count;
        _blob.AddRange(svg);
        _entries[nameKey] = (offset, svg.Length);
        return this;
    }

    /// <summary>Builds the immutable lookup.</summary>
    /// <returns>The composed <see cref="MdiIconLookup"/>.</returns>
    public MdiIconLookup Build()
    {
        var lookup = new MdiIconLookup([.. _blob], _entries);
        _entriesShared = true;
        return lookup;
    }
}
