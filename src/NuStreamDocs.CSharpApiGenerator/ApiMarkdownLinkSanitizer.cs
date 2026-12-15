// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Markdown.Common;

namespace NuStreamDocs.CSharpApiGenerator;

/// <summary>Escapes raw C# generic angle brackets inside Markdown link labels so generic type names do not parse as HTML tags.</summary>
internal static class ApiMarkdownLinkSanitizer
{
    /// <summary>Sentinel indicating no closing bracket was matched.</summary>
    private const int NoMatch = -1;

    /// <summary>Extra capacity reserved when growing the output buffer for entity escapes.</summary>
    private const int EscapeHeadroomBytes = 32;

    /// <summary>Bytes skipped for a backslash escape pair.</summary>
    private const int EscapedPairLength = 2;

    /// <summary>Gets the 4-space-indented <c>h6</c> prefix emitted for collapsible method overloads.</summary>
    private static ReadOnlySpan<byte> IndentedOverloadH6Prefix => "    ###### "u8;

    /// <summary>
    /// Returns <paramref name="markdown"/> with raw <c>&lt;</c> and <c>&gt;</c> inside Markdown link labels escaped as HTML
    /// entities and skipped <c>h6</c> overload headings converted to bold labels.
    /// </summary>
    /// <param name="markdown">Generated UTF-8 Markdown bytes.</param>
    /// <returns>The original array when no sanitization is required; otherwise a sanitized copy.</returns>
    internal static byte[] EscapeLinkLabelAngles(byte[] markdown)
    {
        var span = markdown.AsSpan();
        if ((span.IndexOf((byte)'[') < 0 || span.IndexOf((byte)'<') < 0)
            && span.IndexOf(IndentedOverloadH6Prefix) < 0)
        {
            return markdown;
        }

        ArrayBufferWriter<byte>? writer = null;
        var flushed = 0;
        var cursor = 0;
        while (cursor < span.Length)
        {
            cursor = StepMarkdownCursor(span, cursor, ref writer, ref flushed);
        }

        if (writer is null)
        {
            return markdown;
        }

        if (flushed < span.Length)
        {
            writer.Write(span[flushed..]);
        }

        return writer.WrittenSpan.ToArray();
    }

    /// <summary>Advances the Markdown scan cursor by one code region, link label, or plain byte.</summary>
    /// <param name="span">Full UTF-8 Markdown source.</param>
    /// <param name="cursor">Current byte offset.</param>
    /// <param name="writer">Lazily allocated output buffer when a rewrite occurs.</param>
    /// <param name="flushed">Offset up to which <paramref name="span"/> has been written into <paramref name="writer"/>.</param>
    /// <returns>Next scan offset.</returns>
    private static int StepMarkdownCursor(
        ReadOnlySpan<byte> span,
        int cursor,
        ref ArrayBufferWriter<byte>? writer,
        ref int flushed)
    {
        if (MarkdownCodeScanner.AtLineStart(span, cursor))
        {
            if (MarkdownCodeScanner.TryConsumeFence(span, cursor, out var fenceEnd))
            {
                return fenceEnd;
            }

            if (TryRewriteIndentedOverloadHeading(span, cursor, ref writer, ref flushed, out var lineEnd))
            {
                return lineEnd;
            }
        }

        var current = span[cursor];
        if (current is (byte)'`')
        {
            return MarkdownCodeScanner.ConsumeInlineCode(span, cursor);
        }

        if (current is not (byte)'[' || IsBackslashEscaped(span, cursor))
        {
            return cursor + 1;
        }

        var closeBracket = FindLinkLabelEnd(span, cursor + 1, out var needsAngleEscape);
        if (closeBracket <= cursor)
        {
            return cursor + 1;
        }

        if (needsAngleEscape)
        {
            writer ??= new(span.Length + EscapeHeadroomBytes);
            var openLabel = cursor + 1;
            writer.Write(span[flushed..openLabel]);
            WriteEscapedLabel(span[openLabel..closeBracket], writer);
            flushed = closeBracket;
        }

        return closeBracket + 1;
    }

    /// <summary>Rewrites an indented <c>###### N. Overload</c> heading inside a collapsible member block to a bold label so it does not skip heading levels.</summary>
    /// <param name="span">Full UTF-8 Markdown source.</param>
    /// <param name="cursor">Line-start offset.</param>
    /// <param name="writer">Lazily allocated output buffer.</param>
    /// <param name="flushed">Offset up to which <paramref name="span"/> has been copied.</param>
    /// <param name="lineEnd">Offset at the end of the rewritten line content (before its terminator).</param>
    /// <returns>True when an indented <c>h6</c> heading line was rewritten.</returns>
    private static bool TryRewriteIndentedOverloadHeading(
        ReadOnlySpan<byte> span,
        int cursor,
        ref ArrayBufferWriter<byte>? writer,
        ref int flushed,
        out int lineEnd)
    {
        lineEnd = 0;
        if (!span[cursor..].StartsWith(IndentedOverloadH6Prefix))
        {
            return false;
        }

        var textStart = cursor + IndentedOverloadH6Prefix.Length;
        var relEnd = span[textStart..].IndexOfAny((byte)'\r', (byte)'\n');
        lineEnd = relEnd < 0 ? span.Length : textStart + relEnd;
        var text = span[textStart..lineEnd].TrimEnd((byte)' ');
        if (text.IsEmpty)
        {
            return false;
        }

        writer ??= new(span.Length + EscapeHeadroomBytes);
        writer.Write(span[flushed..cursor]);
        writer.Write("    **"u8);
        writer.Write(text);
        writer.Write("**"u8);
        flushed = lineEnd;
        return true;
    }

    /// <summary>Finds the closing <c>]</c> of a Markdown link label starting at <paramref name="labelStart"/>.</summary>
    /// <param name="source">Full UTF-8 Markdown source.</param>
    /// <param name="labelStart">Offset immediately after the opening <c>[</c>.</param>
    /// <param name="needsAngleEscape">True when the label contains unescaped angle brackets outside inline code and no HTML closing tag.</param>
    /// <returns>Offset of the closing <c>]</c> when followed by <c>(</c> or <c>[</c>; otherwise <see cref="NoMatch"/>.</returns>
    private static int FindLinkLabelEnd(ReadOnlySpan<byte> source, int labelStart, out bool needsAngleEscape)
    {
        LabelScanState state = new() { Depth = 1 };
        var p = labelStart;
        while (p < source.Length)
        {
            var next = StepLabelByte(source, p, ref state);
            if (next < 0)
            {
                needsAngleEscape = false;
                return NoMatch;
            }

            if (state.Depth is 0)
            {
                var isLinkTarget = p + 1 < source.Length && source[p + 1] is (byte)'(' or (byte)'[';
                needsAngleEscape = isLinkTarget && state.SawAngle && !state.SawCloseHtmlTag;
                return isLinkTarget ? p : NoMatch;
            }

            p = next;
        }

        needsAngleEscape = false;
        return NoMatch;
    }

    /// <summary>Processes one byte inside a candidate link label and returns the next offset, or <see cref="NoMatch"/> on newline.</summary>
    /// <param name="source">Full UTF-8 Markdown source.</param>
    /// <param name="offset">Current byte offset.</param>
    /// <param name="state">Running bracket and angle-bracket state.</param>
    /// <returns>Next offset to inspect, or <see cref="NoMatch"/> when a line break aborts the label.</returns>
    private static int StepLabelByte(ReadOnlySpan<byte> source, int offset, ref LabelScanState state)
    {
        var current = source[offset];
        switch (current)
        {
            case (byte)'\n' or (byte)'\r':
                {
                    return NoMatch;
                }

            case (byte)'`':
                {
                    return MarkdownCodeScanner.ConsumeInlineCode(source, offset);
                }

            case (byte)'\\':
                {
                    return offset + 1 < source.Length ? offset + EscapedPairLength : offset + 1;
                }

            case (byte)'<':
                {
                    state.SawAngle = true;
                    if (offset + 1 < source.Length && source[offset + 1] is (byte)'/')
                    {
                        state.SawCloseHtmlTag = true;
                    }

                    return offset + 1;
                }

            case (byte)'[':
                {
                    state.Depth++;
                    return offset + 1;
                }

            case (byte)']':
                {
                    state.Depth--;
                    return offset + 1;
                }

            default:
                {
                    return offset + 1;
                }
        }
    }

    /// <summary>Writes <paramref name="label"/> into <paramref name="writer"/>, escaping <c>&lt;</c> and <c>&gt;</c> outside inline code spans.</summary>
    /// <param name="label">Link label interior bytes.</param>
    /// <param name="writer">Destination buffer.</param>
    private static void WriteEscapedLabel(ReadOnlySpan<byte> label, ArrayBufferWriter<byte> writer)
    {
        var p = 0;
        while (p < label.Length)
        {
            var b = label[p];
            if (b is (byte)'`')
            {
                var codeEnd = MarkdownCodeScanner.ConsumeInlineCode(label, p);
                writer.Write(label[p..codeEnd]);
                p = codeEnd;
                continue;
            }

            switch (b)
            {
                case (byte)'<':
                    {
                        writer.Write("&lt;"u8);
                        break;
                    }

                case (byte)'>':
                    {
                        writer.Write("&gt;"u8);
                        break;
                    }

                default:
                    {
                        var dst = writer.GetSpan(1);
                        dst[0] = b;
                        writer.Advance(1);
                        break;
                    }
            }

            p++;
        }
    }

    /// <summary>Returns true when <paramref name="offset"/> is preceded by an odd number of backslashes.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Candidate byte offset.</param>
    /// <returns>True when escaped.</returns>
    private static bool IsBackslashEscaped(ReadOnlySpan<byte> source, int offset)
    {
        var count = 0;
        for (var p = offset - 1; p >= 0 && source[p] is (byte)'\\'; p--)
        {
            count++;
        }

        return (count & 1) is 1;
    }

    /// <summary>Mutable bracket and HTML-tag tracking state while scanning one link label.</summary>
    private struct LabelScanState
    {
        /// <summary>Gets or sets the open bracket depth.</summary>
        public int Depth { get; set; }

        /// <summary>Gets or sets a value indicating whether <c>&lt;</c> appeared outside inline code.</summary>
        public bool SawAngle { get; set; }

        /// <summary>Gets or sets a value indicating whether <c>&lt;/</c> appeared outside inline code.</summary>
        public bool SawCloseHtmlTag { get; set; }
    }
}
