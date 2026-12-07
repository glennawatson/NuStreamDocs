// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Export;

/// <summary>Resolves print routes case-insensitively unless two chapters require distinct exact spellings.</summary>
internal sealed class ExportRouteLookup
{
    /// <summary>Unambiguous chapter targets; an empty value marks a case collision.</summary>
    private readonly Dictionary<string, byte[]> _routes = [with(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Exact spellings of routes that collide under case-insensitive lookup.</summary>
    private Dictionary<string, byte[]>? _variants;

    /// <summary>Registers one route spelling for a chapter.</summary>
    /// <param name="key">Normalized route path.</param>
    /// <param name="sectionId">Nonempty chapter ID.</param>
    internal void Add(ReadOnlySpan<char> key, byte[] sectionId)
    {
        var routes = _routes.GetAlternateLookup<ReadOnlySpan<char>>();
        if (!routes.TryGetValue(key, out var originalKey, out var originalId))
        {
            _ = routes.TryAdd(key, sectionId);
            return;
        }

        if (ReferenceEquals(originalId, sectionId))
        {
            return;
        }

        _variants ??= [with(StringComparer.Ordinal)];
        if (originalId.Length != 0)
        {
            _variants[originalKey] = originalId;
            _routes[originalKey] = [];
        }

        _variants.GetAlternateLookup<ReadOnlySpan<char>>()[key] = sectionId;
    }

    /// <summary>Resolves an exact spelling, or the only chapter matching a differently cased route.</summary>
    /// <param name="key">Normalized route path.</param>
    /// <param name="sectionId">Target ID when found.</param>
    /// <returns>Whether the route identifies one chapter.</returns>
    internal bool TryGetValue(ReadOnlySpan<char> key, out byte[] sectionId) =>
        _routes.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(key, out sectionId!)
        && (sectionId.Length != 0 || _variants!.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(key, out sectionId!));
}
