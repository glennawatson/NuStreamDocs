// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.Markdown;

namespace NuStreamDocs.Announcement;

/// <summary>Writes the announcement bar markup and finds where it goes in a themed page.</summary>
internal static class AnnouncementBar
{
    /// <summary>Number of hex digits in a <c>\uXXXX</c> escape.</summary>
    private const int UnicodeEscapeDigits = 4;

    /// <summary>Bits in one hex digit.</summary>
    private const int BitsPerHexDigit = 4;

    /// <summary>Lowest byte value that is not an ASCII control character.</summary>
    private const byte FirstPrintable = 0x20;

    /// <summary>Gets the lowercase hex digits.</summary>
    private static ReadOnlySpan<byte> HexDigits => "0123456789abcdef"u8;

    /// <summary>Gets the bytes that open the page body.</summary>
    private static ReadOnlySpan<byte> BodyOpen => "<body"u8;

    /// <summary>Gets the script that hides a previously dismissed bar and wires the close button, up to the dismissal id.</summary>
    private static ReadOnlySpan<byte> ScriptStart =>
        "<script>(function(){var b=document.getElementById(\"nd-announce\"),k=\"nd-announce:"u8;

    /// <summary>Gets the rest of the script, after the dismissal id.</summary>
    private static ReadOnlySpan<byte> ScriptEnd =>
        ("\";if(!b){return}try{if(localStorage.getItem(k)){b.hidden=true;return}}catch(e){}"u8
        + "var x=b.querySelector(\".nd-announce__close\");"u8
        + "if(x){x.addEventListener(\"click\",function(){b.hidden=true;try{localStorage.setItem(k,\"1\")}catch(e){}})}})();</script>\n"u8);

    /// <summary>Finds the offset just past the opening <c>&lt;body&gt;</c> tag.</summary>
    /// <param name="html">Themed page HTML.</param>
    /// <returns>The offset where the bar goes, or -1 when the page has no body.</returns>
    internal static int FindBodyContentStart(ReadOnlySpan<byte> html)
    {
        var from = 0;
        while (from < html.Length)
        {
            var rel = html[from..].IndexOf(BodyOpen);
            if (rel < 0)
            {
                return -1;
            }

            var after = from + rel + BodyOpen.Length;
            if (after < html.Length && (html[after] is (byte)'>' || AsciiByteHelpers.IsAsciiWhitespace(html[after])))
            {
                return FindTagEnd(html, after);
            }

            from = after;
        }

        return -1;
    }

    /// <summary>Writes the bar, rendering <paramref name="markdown"/> as inline Markdown.</summary>
    /// <param name="output">Destination.</param>
    /// <param name="markdown">UTF-8 inline Markdown for the message.</param>
    /// <param name="id">UTF-8 dismissal id; ignored when <paramref name="dismissible"/> is false.</param>
    /// <param name="dismissible">True to add the close button and the script that remembers the choice.</param>
    internal static void Write(IBufferWriter<byte> output, ReadOnlySpan<byte> markdown, ReadOnlySpan<byte> id, bool dismissible)
    {
        output.Write("<div class=\"nd-announce\" id=\"nd-announce\" role=\"region\" aria-label=\"Announcement\">\n<div class=\"nd-announce__text\">"u8);
        InlineRenderer.Render(markdown, output);
        output.Write("</div>\n"u8);
        if (!dismissible)
        {
            output.Write("</div>\n"u8);
            return;
        }

        output.Write("<button type=\"button\" class=\"nd-announce__close\" aria-label=\"Dismiss announcement\"><span aria-hidden=\"true\">&times;</span></button>\n</div>\n"u8);

        // Runs straight after the bar so a remembered dismissal hides it before first paint.
        output.Write(ScriptStart);
        WriteJsStringContent(output, id);
        output.Write(ScriptEnd);
    }

    /// <summary>Finds the end of an opening tag, skipping any <c>&gt;</c> inside quoted attribute values.</summary>
    /// <param name="html">Page HTML.</param>
    /// <param name="start">Offset inside the tag, after its name.</param>
    /// <returns>The offset just past the closing <c>&gt;</c>, or -1 when the tag never closes.</returns>
    private static int FindTagEnd(ReadOnlySpan<byte> html, int start)
    {
        byte quote = 0;
        for (var i = start; i < html.Length; i++)
        {
            var b = html[i];
            if (quote is not 0)
            {
                quote = b == quote ? (byte)0 : quote;
                continue;
            }

            if (b is (byte)'>')
            {
                return i + 1;
            }

            quote = b is (byte)'"' or (byte)'\'' ? b : (byte)0;
        }

        return -1;
    }

    /// <summary>Returns true when <paramref name="b"/> must be written as a <c>\uXXXX</c> escape inside an inline script string.</summary>
    /// <param name="b">UTF-8 byte.</param>
    /// <returns>True for control characters and the characters that could end the string or the script element.</returns>
    private static bool NeedsJsEscape(byte b) =>
        b < FirstPrintable || b is (byte)'"' or (byte)'\\' or (byte)'<' or (byte)'>' or (byte)'&' or (byte)'\'' or 0x7f;

    /// <summary>Writes <paramref name="value"/> so it is safe inside a double-quoted JavaScript string in an inline script.</summary>
    /// <param name="output">Destination.</param>
    /// <param name="value">UTF-8 bytes to escape.</param>
    private static void WriteJsStringContent(IBufferWriter<byte> output, ReadOnlySpan<byte> value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            var b = value[i];
            if (!NeedsJsEscape(b))
            {
                output.Write(value.Slice(i, 1));
                continue;
            }

            output.Write("\\u"u8);
            for (var shift = (UnicodeEscapeDigits - 1) * BitsPerHexDigit; shift >= 0; shift -= BitsPerHexDigit)
            {
                output.Write(HexDigits.Slice((b >> shift) & 0xf, 1));
            }
        }
    }
}
