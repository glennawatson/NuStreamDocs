// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Markdown;

/// <summary>
/// Decides whether a tag name is a real HTML, SVG or MathML element (or a custom element).
/// Inline text such as <c>List&lt;T&gt;</c> is not raw HTML, so it renders as text instead of a stray element.
/// </summary>
internal static class KnownHtmlElements
{
    /// <summary>Longest known element name, used to reject longer names without searching.</summary>
    private const int MaxNameLength = 16;

    /// <summary>Distance between upper-case and lower-case ASCII letters.</summary>
    private const int AsciiCaseOffset = 'a' - 'A';

    /// <summary>Divisor used to find the midpoint of the binary-search range.</summary>
    private const int HalfDivisor = 2;

    /// <summary>Hyphen byte; every custom element name contains one.</summary>
    private const byte Hyphen = (byte)'-';

    /// <summary>Lower-case element names sorted by ordinal byte order for binary search.</summary>
    private static readonly byte[][] SortedNames = BuildSortedNames();

    /// <summary>Returns true when <paramref name="name"/> is a known element or a custom element name.</summary>
    /// <param name="name">Tag name bytes, ASCII letters, digits and hyphens.</param>
    /// <returns>True for a known element, case-insensitively, or any name containing a hyphen.</returns>
    internal static bool IsKnown(ReadOnlySpan<byte> name)
    {
        if (name.IndexOf(Hyphen) >= 0)
        {
            return true;
        }

        if (name.Length is 0 or > MaxNameLength)
        {
            return false;
        }

        Span<byte> lower = stackalloc byte[MaxNameLength];
        var key = lower[..name.Length];
        for (var i = 0; i < name.Length; i++)
        {
            var b = name[i];
            key[i] = b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b + AsciiCaseOffset) : b;
        }

        var low = 0;
        var high = SortedNames.Length - 1;
        while (low <= high)
        {
            var mid = low + ((high - low) / HalfDivisor);
            var order = key.SequenceCompareTo(SortedNames[mid]);
            if (order is 0)
            {
                return true;
            }

            if (order < 0)
            {
                high = mid - 1;
            }
            else
            {
                low = mid + 1;
            }
        }

        return false;
    }

    /// <summary>Builds the sorted UTF-8 name table.</summary>
    /// <returns>Sorted lower-case element names.</returns>
    private static byte[][] BuildSortedNames()
    {
        string[] names =
        [
            "a", "abbr", "acronym", "address", "area", "article", "aside", "audio",
            "b", "base", "bdi", "bdo", "big", "blockquote", "body", "br", "button",
            "canvas", "caption", "center", "cite", "code", "col", "colgroup",
            "data", "datalist", "dd", "del", "details", "dfn", "dialog", "dir", "div", "dl", "dt",
            "em", "embed",
            "fieldset", "figcaption", "figure", "font", "footer", "form", "frame", "frameset",
            "h1", "h2", "h3", "h4", "h5", "h6", "head", "header", "hgroup", "hr", "html",
            "i", "iframe", "img", "input", "ins",
            "kbd",
            "label", "legend", "li", "link",
            "main", "map", "mark", "marquee", "menu", "meta", "meter",
            "nav", "nobr", "noscript",
            "object", "ol", "optgroup", "option", "output",
            "p", "param", "picture", "pre", "progress",
            "q",
            "rp", "rt", "ruby",
            "s", "samp", "script", "search", "section", "select", "slot", "small", "source", "span", "strike", "strong", "style", "sub", "summary", "sup",
            "table", "tbody", "td", "template", "textarea", "tfoot", "th", "thead", "time", "title", "tr", "track", "tt",
            "u", "ul",
            "var", "video",
            "wbr",
            "svg", "g", "path", "circle", "ellipse", "line", "polyline", "polygon", "rect", "text", "tspan",
            "defs", "use", "symbol", "clippath", "mask", "pattern", "marker", "lineargradient", "radialgradient", "stop", "filter", "foreignobject",
            "math", "mi", "mn", "mo", "mrow", "msup", "msub", "mfrac", "msqrt", "mtext",
        ];

        var table = new byte[names.Length][];
        for (var i = 0; i < names.Length; i++)
        {
            table[i] = System.Text.Encoding.ASCII.GetBytes(names[i]);
        }

        Array.Sort(table, static (left, right) => left.AsSpan().SequenceCompareTo(right));
        return table;
    }
}
