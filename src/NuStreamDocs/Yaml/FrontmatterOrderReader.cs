// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Yaml;

/// <summary>
/// Reads a page's front-matter <c>Order:</c> integer (Statiq convention) without parsing the
/// whole document. Drives nav-tree ordering: pages and sections with an explicit
/// <c>Order:</c> sort by that value first, then fall back to alphabetical.
/// </summary>
public static class FrontmatterOrderReader
{
    /// <summary>Tries to read the <c>Order:</c> integer from the front-matter of <paramref name="absolutePath"/>.</summary>
    /// <param name="absolutePath">Absolute path to a markdown page.</param>
    /// <param name="order">The parsed integer on success.</param>
    /// <returns>True when an integer <c>Order:</c> (or lower-cased <c>order:</c>) value is present and parsed cleanly.</returns>
    public static bool TryRead(in FilePath absolutePath, out int order)
    {
        order = 0;
        if (absolutePath.IsEmpty)
        {
            return false;
        }

        Span<byte> buffer = stackalloc byte[YamlByteScanner.FrontmatterPeekBytes];
        return TryParse(buffer[..YamlByteScanner.ReadFrontmatterHead(absolutePath, buffer)], out order);
    }

    /// <summary>Reads the page order from an already loaded Markdown prefix.</summary>
    /// <param name="prefix">UTF-8 source starting at the beginning of the file.</param>
    /// <param name="order">The parsed order on success.</param>
    /// <returns>True when the prefix contains a valid order.</returns>
    public static bool TryParse(ReadOnlySpan<byte> prefix, out int order)
    {
        order = 0;
        var scalar = FrontmatterValueExtractor.GetScalar(prefix, "Order"u8);
        if (scalar.IsEmpty)
        {
            scalar = FrontmatterValueExtractor.GetScalar(prefix, "order"u8);
        }

        return !scalar.IsEmpty && Utf8IntParser.TryParseInt(scalar, out order);
    }
}
