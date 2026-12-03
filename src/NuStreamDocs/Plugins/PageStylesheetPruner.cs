// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Plugins;

/// <summary>Removes a plugin's stylesheet link from a rendered page that has none of the plugin's markup.</summary>
/// <remarks>
/// Head extras are the same on every page, so a plugin's stylesheet is linked even where the plugin rendered nothing.
/// Each unused link is a render-blocking request, so plugins call this after rendering to drop it.
/// </remarks>
public static class PageStylesheetPruner
{
    /// <summary>Tiebreak that orders pruning after the theme has written the page head.</summary>
    private const int AfterThemeTiebreak = 10;

    /// <summary>Gets the post-render priority a plugin uses when it prunes its stylesheet, after the theme writes the page head.</summary>
    public static PluginPriority PostRenderPriority => new(PluginBand.Latest, AfterThemeTiebreak);

    /// <summary>Gets the bytes that open the page body.</summary>
    private static ReadOnlySpan<byte> BodyOpen => "<body"u8;

    /// <summary>Gets the bytes that open a link element.</summary>
    private static ReadOnlySpan<byte> LinkOpen => "<link"u8;

    /// <summary>Returns true when <paramref name="html"/> links the stylesheet but its body has no <paramref name="bodyMarker"/>.</summary>
    /// <param name="html">Rendered page HTML.</param>
    /// <param name="stylesheetPath">Path the link's <c>href</c> ends with, such as <c>assets/extensions/tabs.css</c>.</param>
    /// <param name="bodyMarker">Markup the plugin writes into the body when the page uses it.</param>
    /// <returns>True when the link can be removed.</returns>
    public static bool IsUnused(ReadOnlySpan<byte> html, ReadOnlySpan<byte> stylesheetPath, ReadOnlySpan<byte> bodyMarker)
    {
        var bodyStart = html.IndexOf(BodyOpen);
        return bodyStart >= 0
               && TryFindLink(html[..bodyStart], stylesheetPath, out _, out _)
               && html[bodyStart..].IndexOf(bodyMarker) < 0;
    }

    /// <summary>Writes <paramref name="html"/> to <paramref name="output"/> without the stylesheet's link element.</summary>
    /// <param name="html">Rendered page HTML.</param>
    /// <param name="stylesheetPath">Path the link's <c>href</c> ends with.</param>
    /// <param name="output">Destination.</param>
    public static void WriteWithoutLink(ReadOnlySpan<byte> html, ReadOnlySpan<byte> stylesheetPath, IBufferWriter<byte> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var bodyStart = html.IndexOf(BodyOpen);
        var head = bodyStart < 0 ? html : html[..bodyStart];
        if (!TryFindLink(head, stylesheetPath, out var start, out var end))
        {
            output.Write(html);
            return;
        }

        output.Write(html[..start]);
        output.Write(html[end..]);
    }

    /// <summary>Finds the <c>&lt;link&gt;</c> element whose <c>href</c> ends with <paramref name="stylesheetPath"/>.</summary>
    /// <param name="head">Page HTML before the body.</param>
    /// <param name="stylesheetPath">Path the link's <c>href</c> ends with.</param>
    /// <param name="start">Offset of the link's <c>&lt;</c>.</param>
    /// <param name="end">Offset just past the link's <c>&gt;</c>, and past one following newline.</param>
    /// <returns>True when the link was found.</returns>
    private static bool TryFindLink(ReadOnlySpan<byte> head, ReadOnlySpan<byte> stylesheetPath, out int start, out int end)
    {
        start = 0;
        end = 0;
        var searchFrom = 0;
        while (searchFrom < head.Length)
        {
            var rel = head[searchFrom..].IndexOf(stylesheetPath);
            if (rel < 0)
            {
                return false;
            }

            var pathEnd = searchFrom + rel + stylesheetPath.Length;
            searchFrom = pathEnd;
            if (TryGetLinkBounds(head, pathEnd, out start, out end))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets the bounds of the <c>&lt;link&gt;</c> element whose quoted <c>href</c> value ends at <paramref name="pathEnd"/>.</summary>
    /// <param name="head">Page HTML before the body.</param>
    /// <param name="pathEnd">Offset just past the matched path.</param>
    /// <param name="start">Offset of the link's <c>&lt;</c>.</param>
    /// <param name="end">Offset just past the link's <c>&gt;</c>, and past one following newline.</param>
    /// <returns>True when the path closes a quoted value inside a link element.</returns>
    private static bool TryGetLinkBounds(ReadOnlySpan<byte> head, int pathEnd, out int start, out int end)
    {
        start = head[..pathEnd].LastIndexOf((byte)'<');
        end = 0;
        var close = head[pathEnd..].IndexOf((byte)'>');
        if (pathEnd >= head.Length
            || head[pathEnd] is not ((byte)'"' or (byte)'\'')
            || start < 0
            || close < 0
            || !AsciiByteHelpers.StartsWithIgnoreAsciiCase(head, start, LinkOpen))
        {
            return false;
        }

        end = pathEnd + close + 1;
        if (end < head.Length && head[end] is (byte)'\n')
        {
            end++;
        }

        return true;
    }
}
