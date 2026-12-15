// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Html;

namespace NuStreamDocs.MarkdownExtensions.AttrList.Bytes;

/// <summary>Helpers for locating the <c>{: ... }</c> attr-list marker in UTF-8 HTML and emitting the rewritten opening tag once a parsed attribute set is in hand.</summary>
internal static class AttrListMarker
{
    /// <summary>Stack-buffer cap for class tokens parsed out of one attr-list body. Real-world tokens fit comfortably; overflow is silently truncated.</summary>
    private const int MaxClassTokens = 16;

    /// <summary>Stack-buffer cap for key/value pairs parsed out of one attr-list body.</summary>
    private const int MaxKvPairs = 16;

    /// <summary>Sentinel start offset signalling "no token captured".</summary>
    private const int NoOffset = -1;

    /// <summary>Returns the earliest opener offset within <paramref name="span"/>, or -1 when none is present.</summary>
    /// <param name="span">UTF-8 search span.</param>
    /// <returns>Earliest opener offset or -1.</returns>
    /// <remarks>The caller still re-validates via <see cref="TryMatchMarker"/> so the lead-byte lookahead applies.</remarks>
    internal static int IndexOfOpener(ReadOnlySpan<byte> span)
    {
        var earliest = -1;
        var p = 0;
        while (p < span.Length)
        {
            var rel = span[p..].IndexOf((byte)'{');
            if (rel < 0)
            {
                break;
            }

            var brace = p + rel;
            if (brace + 1 < span.Length && IsRecognizedOpenerLead(span[brace + 1]))
            {
                earliest = brace;
                break;
            }

            p = brace + 1;
        }

        return earliest;
    }

    /// <summary>Tries to match an attr-list marker (<c>{: ...}</c> or <c>{ ... }</c>) starting at or just after <paramref name="p"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="p">Candidate offset.</param>
    /// <param name="contentStart">First byte of the inner attr-list text on success.</param>
    /// <param name="contentEnd">Offset of the closing <c>}</c> on success.</param>
    /// <param name="markerEnd">Offset just past the closing <c>}</c> on success.</param>
    /// <returns>True when a well-formed marker was found.</returns>
    internal static bool TryMatchMarker(
        ReadOnlySpan<byte> source,
        int p,
        out int contentStart,
        out int contentEnd,
        out int markerEnd)
    {
        contentStart = NoOffset;
        contentEnd = NoOffset;
        markerEnd = NoOffset;

        if (!TryMatchOpener(source, p, out var afterOpener))
        {
            return false;
        }

        var inside = AsciiByteHelpers.SkipWhitespace(source, afterOpener);
        var close = FindMatchingCloseBrace(source, inside);
        if (close < 0)
        {
            return false;
        }

        contentStart = inside;
        contentEnd = TrimTrailingWhitespace(source, inside, close);
        markerEnd = close + 1;
        return contentEnd >= contentStart;
    }

    /// <summary>Emits the merged attribute fragment into <paramref name="sink"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="existingAttrsStart">Offset of the existing attribute fragment.</param>
    /// <param name="existingAttrsEnd">Offset just past the existing attribute fragment.</param>
    /// <param name="attrListStart">Offset of the inner attr-list text.</param>
    /// <param name="attrListEnd">Offset just past the inner attr-list text.</param>
    /// <param name="sink">UTF-8 sink.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void EmitMerged(
        ReadOnlySpan<byte> source,
        int existingAttrsStart,
        int existingAttrsEnd,
        int attrListStart,
        int attrListEnd,
        IBufferWriter<byte> sink) =>
        EmitMerged(source, existingAttrsStart, existingAttrsEnd, attrListStart, attrListEnd, false, sink);

    /// <summary>Emits the merged attribute fragment into <paramref name="sink"/>, optionally dropping an empty <c>href=""</c> when turning an empty anchor into an <c>id</c> target.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="existingAttrsStart">Offset of the existing attribute fragment.</param>
    /// <param name="existingAttrsEnd">Offset just past the existing attribute fragment.</param>
    /// <param name="attrListStart">Offset of the inner attr-list text.</param>
    /// <param name="attrListEnd">Offset just past the inner attr-list text.</param>
    /// <param name="omitEmptyHrefOnIdTarget">True when rewriting an empty <c>&lt;a&gt;&lt;/a&gt;</c> element so an empty <c>href=""</c> is omitted once an <c>id</c> target is attached.</param>
    /// <param name="sink">UTF-8 sink.</param>
    internal static void EmitMerged(
        ReadOnlySpan<byte> source,
        int existingAttrsStart,
        int existingAttrsEnd,
        int attrListStart,
        int attrListEnd,
        bool omitEmptyHrefOnIdTarget,
        IBufferWriter<byte> sink)
    {
        // Pre-grow the sink for the merged attribute output so the per-attribute writes
        // inside this method don't fan out into an Array.Resize doubling chain. Output is
        // bounded by the existing attrs + the attr-list interior + a small per-pair margin.
        const int AttrListMergeMargin = 64;
        var hint = existingAttrsEnd - existingAttrsStart + attrListEnd - attrListStart + AttrListMergeMargin;
        if (hint > 0)
        {
            _ = sink.GetSpan(hint);
        }

        Span<ByteRange> classBuffer = stackalloc ByteRange[MaxClassTokens];
        Span<KvRange> attributeBuffer = stackalloc KvRange[MaxKvPairs];
        Span<bool> emittedAttributes = stackalloc bool[MaxKvPairs];
        AttrListBuffers buffers = new(classBuffer, attributeBuffer, emittedAttributes);

        ParseAttrList(source, attrListStart, attrListEnd, ref buffers);

        var pos = existingAttrsStart;
        while (TryReadExistingAttribute(source, ref pos, existingAttrsEnd, out var nameRange, out var valueRange))
        {
            EmitOneExistingAttr(source, nameRange, valueRange, omitEmptyHrefOnIdTarget, ref buffers, sink);
        }

        if (!buffers.IdRange.IsEmpty && !buffers.IdEmitted)
        {
            EmitIdAttr(source, buffers.IdRange, sink);
        }

        if (buffers.ClassCount > 0 && !buffers.ClassEmitted)
        {
            EmitClassAttr(source, default, buffers.Classes, sink);
        }

        for (var i = 0; i < buffers.KvCount; i++)
        {
            if (!buffers.KvEmitted[i])
            {
                EmitKvAttr(source, buffers.KvBuffer[i], sink);
            }
        }
    }

    /// <summary>Parses <paramref name="source"/>'s attr-list body into <paramref name="buffers"/>'s stack-local ranges.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="attrListStart">Body start.</param>
    /// <param name="attrListEnd">Body end.</param>
    /// <param name="buffers">Mutable parse-state buffers.</param>
    private static void ParseAttrList(
        ReadOnlySpan<byte> source,
        int attrListStart,
        int attrListEnd,
        ref AttrListBuffers buffers)
    {
        var i = attrListStart;
        while (i < attrListEnd)
        {
            var b = source[i];
            if (AsciiByteHelpers.IsAsciiWhitespace(b))
            {
                i++;
                continue;
            }

            switch (b)
            {
                case (byte)'#':
                    {
                        i = ReadToken(source, i + 1, attrListEnd, out var range);
                        if (!range.IsEmpty)
                        {
                            buffers.IdRange = range;
                        }

                        continue;
                    }

                case (byte)'.':
                    {
                        i = ReadToken(source, i + 1, attrListEnd, out var range);
                        buffers.AppendClass(range);
                        continue;
                    }

                default:
                    {
                        i = ReadKeyValue(source, i, attrListEnd, ref buffers);
                        break;
                    }
            }
        }
    }

    /// <summary>Reads a non-whitespace token starting at <paramref name="offset"/> and bounded by <paramref name="end"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Start offset.</param>
    /// <param name="end">Hard end (exclusive).</param>
    /// <param name="range">Token range on success; zero-length when the offset starts on whitespace.</param>
    /// <returns>Cursor just past the token.</returns>
    private static int ReadToken(ReadOnlySpan<byte> source, int offset, int end, out ByteRange range)
    {
        var start = offset;
        while (offset < end && !AsciiByteHelpers.IsAsciiWhitespace(source[offset]))
        {
            offset++;
        }

        range = new(start, offset - start);
        return offset;
    }

    /// <summary>Reads one <c>key=value</c> (or bare <c>key</c>) pair at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Start offset.</param>
    /// <param name="end">Hard end (exclusive).</param>
    /// <param name="buffers">Mutable parse-state buffers.</param>
    /// <returns>Cursor just past the pair.</returns>
    private static int ReadKeyValue(ReadOnlySpan<byte> source, int offset, int end, ref AttrListBuffers buffers)
    {
        var keyStart = offset;
        while (offset < end && source[offset] is not ((byte)'=' or (byte)' ' or (byte)'\t'))
        {
            offset++;
        }

        ByteRange keyRange = new(keyStart, offset - keyStart);
        if (offset >= end || source[offset] is not (byte)'=')
        {
            buffers.AppendKv(keyRange, new(NoOffset, 0));
            return offset;
        }

        offset++; // skip '='
        offset = ReadAttrListValue(source, offset, end, out var valueRange);
        buffers.AppendKv(keyRange, valueRange);
        return offset;
    }

    /// <summary>Reads an attr-list value (single- or double-quoted, or bare).</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Start offset (just past the <c>=</c>).</param>
    /// <param name="end">Hard end (exclusive).</param>
    /// <param name="valueRange">Value range; sentinel start when no value follows.</param>
    /// <returns>Cursor just past the value.</returns>
    private static int ReadAttrListValue(ReadOnlySpan<byte> source, int offset, int end, out ByteRange valueRange)
    {
        if (offset >= end)
        {
            valueRange = new(NoOffset, 0);
            return offset;
        }

        var quote = source[offset];
        return quote is (byte)'"' or (byte)'\''
            ? ReadQuotedValue(source, offset + 1, end, quote, out valueRange)
            : ReadBareValue(source, offset, end, out valueRange);
    }

    /// <summary>Reads a quoted value bounded by <paramref name="quote"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Offset just past the opening quote.</param>
    /// <param name="end">Hard end (exclusive).</param>
    /// <param name="quote">Quote byte (single or double).</param>
    /// <param name="valueRange">Value range (excluding the quotes).</param>
    /// <returns>Cursor just past the closing quote (or at end if unterminated).</returns>
    private static int ReadQuotedValue(
        ReadOnlySpan<byte> source,
        int offset,
        int end,
        byte quote,
        out ByteRange valueRange)
    {
        var start = offset;
        while (offset < end && source[offset] != quote)
        {
            offset++;
        }

        valueRange = new(start, offset - start);
        return offset < end ? offset + 1 : offset;
    }

    /// <summary>Reads a bare (unquoted) value up to the next whitespace.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Start offset.</param>
    /// <param name="end">Hard end (exclusive).</param>
    /// <param name="valueRange">Value range.</param>
    /// <returns>Cursor at the trailing whitespace or end.</returns>
    private static int ReadBareValue(ReadOnlySpan<byte> source, int offset, int end, out ByteRange valueRange)
    {
        var start = offset;
        while (offset < end && !AsciiByteHelpers.IsAsciiWhitespace(source[offset]))
        {
            offset++;
        }

        valueRange = new(start, offset - start);
        return offset;
    }

    /// <summary>Reads one HTML attribute (<c>name</c>, <c>name=value</c>, or <c>name="value"</c>) at <paramref name="pos"/>; returns ranges into <paramref name="source"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="pos">Cursor; advanced past whitespace and the matched attribute on success.</param>
    /// <param name="end">Hard end (exclusive).</param>
    /// <param name="nameRange">Attribute name range on success.</param>
    /// <param name="valueRange">Attribute value range on success; sentinel start when no <c>=</c> follows.</param>
    /// <returns>True when an attribute was read; false at end-of-input.</returns>
    private static bool TryReadExistingAttribute(
        ReadOnlySpan<byte> source,
        ref int pos,
        int end,
        out ByteRange nameRange,
        out ByteRange valueRange)
    {
        pos = AsciiByteHelpers.SkipWhitespace(source, pos);
        if (pos >= end || !IsAttrNameStart(source[pos]))
        {
            if (pos < end)
            {
                pos++;
            }

            nameRange = new(NoOffset, 0);
            valueRange = new(NoOffset, 0);
            return pos < end;
        }

        pos = AsciiByteHelpers.SkipWhitespace(source, ReadAttrName(source, pos, end, out nameRange));
        if (pos >= end || source[pos] is not (byte)'=')
        {
            valueRange = new(NoOffset, 0);
            return true;
        }

        pos = AsciiByteHelpers.SkipWhitespace(source, pos + 1);
        pos = ReadHtmlAttributeValue(source, pos, end, out valueRange);
        return true;
    }

    /// <summary>Reads an HTML attribute name starting at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Start offset (must be on an attribute-name start byte).</param>
    /// <param name="end">Hard end (exclusive).</param>
    /// <param name="nameRange">Name range.</param>
    /// <returns>Cursor just past the name.</returns>
    private static int ReadAttrName(ReadOnlySpan<byte> source, int offset, int end, out ByteRange nameRange)
    {
        var start = offset;
        offset++;
        while (offset < end && IsAttrNameContinue(source[offset]))
        {
            offset++;
        }

        nameRange = new(start, offset - start);
        return offset;
    }

    /// <summary>Reads a quoted or bare HTML attribute value.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Start offset (just past the <c>=</c>).</param>
    /// <param name="end">Hard end (exclusive).</param>
    /// <param name="valueRange">Value range.</param>
    /// <returns>Cursor just past the value.</returns>
    private static int ReadHtmlAttributeValue(ReadOnlySpan<byte> source, int offset, int end, out ByteRange valueRange)
    {
        if (offset < end)
        {
            var delimiter = source[offset];
            return delimiter is (byte)'"' or (byte)'\''
                ? ReadQuotedValue(source, offset + 1, end, delimiter, out valueRange)
                : ReadBareValue(source, offset, end, out valueRange);
        }

        valueRange = new(NoOffset, 0);
        return offset;
    }

    /// <summary>Emits one existing attribute, applying value overrides for id / class / kv when the name matches the new set.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="nameRange">Existing attribute name range.</param>
    /// <param name="valueRange">Existing attribute value range.</param>
    /// <param name="omitEmptyHrefOnIdTarget">True when an empty <c>href=""</c> without an explicit override should be dropped in favor of the new <c>id</c>.</param>
    /// <param name="buffers">Mutable parse-state buffers; emitted-flags are flipped when an override fires.</param>
    /// <param name="sink">UTF-8 sink.</param>
    private static void EmitOneExistingAttr(
        ReadOnlySpan<byte> source,
        in ByteRange nameRange,
        in ByteRange valueRange,
        bool omitEmptyHrefOnIdTarget,
        ref AttrListBuffers buffers,
        IBufferWriter<byte> sink)
    {
        if (nameRange.Length is 0)
        {
            return;
        }

        var name = source.Slice(nameRange.Start, nameRange.Length);
        if (Ascii.EqualsIgnoreCase(name, "id"u8) && !buffers.IdRange.IsEmpty)
        {
            EmitIdAttr(source, buffers.IdRange, sink);
            buffers.IdEmitted = true;
            return;
        }

        if (Ascii.EqualsIgnoreCase(name, "class"u8) && buffers.ClassCount > 0)
        {
            EmitClassAttr(source, valueRange, buffers.Classes, sink);
            buffers.ClassEmitted = true;
            return;
        }

        var kvs = buffers.Kvs;
        for (var i = 0; i < kvs.Length; i++)
        {
            var attributeKey = source.Slice(kvs[i].Key.Start, kvs[i].Key.Length);
            if (!Ascii.EqualsIgnoreCase(name, attributeKey))
            {
                continue;
            }

            EmitKvAttr(source, kvs[i], sink);
            buffers.KvEmitted[i] = true;
            return;
        }

        if (ShouldOmitEmptyHref(omitEmptyHrefOnIdTarget, !buffers.IdRange.IsEmpty, valueRange, name))
        {
            return;
        }

        EmitVerbatimAttr(source, nameRange, valueRange, sink);
    }

    /// <summary>Returns true when an empty <c>href=""</c> should be dropped because an empty anchor is becoming a pure <c>id</c> target.</summary>
    /// <param name="omitEmptyHrefOnIdTarget">True when the enclosing element is an empty <c>&lt;a&gt;&lt;/a&gt;</c>.</param>
    /// <param name="hasNewId">True when the attr-list assigns an <c>id</c>.</param>
    /// <param name="valueRange">Existing attribute value range.</param>
    /// <param name="name">Existing attribute name bytes.</param>
    /// <returns>True when the empty <c>href</c> attribute should be omitted.</returns>
    private static bool ShouldOmitEmptyHref(
        bool omitEmptyHrefOnIdTarget,
        bool hasNewId,
        in ByteRange valueRange,
        ReadOnlySpan<byte> name) =>
        omitEmptyHrefOnIdTarget
        && hasNewId
        && valueRange is { Start: not NoOffset, Length: 0 }
        && Ascii.EqualsIgnoreCase(name, "href"u8);

    /// <summary>Emits an existing attribute without changing the spelling of its value.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="nameRange">Name range.</param>
    /// <param name="valueRange">Value range; sentinel start emits a bare attribute name.</param>
    /// <param name="sink">UTF-8 sink.</param>
    private static void EmitVerbatimAttr(
        ReadOnlySpan<byte> source,
        in ByteRange nameRange,
        in ByteRange valueRange,
        IBufferWriter<byte> sink)
    {
        Utf8StringWriter.WriteByte(sink, (byte)' ');
        WriteRange(sink, source, nameRange);
        if (valueRange.Start is NoOffset)
        {
            return;
        }

        var singleQuoted = source[valueRange.Start - 1] is (byte)'\'';
        Utf8StringWriter.Write(sink, singleQuoted ? "='"u8 : "=\""u8);
        WriteRange(sink, source, valueRange);
        Utf8StringWriter.WriteByte(sink, singleQuoted ? (byte)'\'' : (byte)'"');
    }

    /// <summary>Emits <c>" id=\"...\""</c> using the new id range.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="idRange">Id range.</param>
    /// <param name="sink">UTF-8 sink.</param>
    private static void EmitIdAttr(ReadOnlySpan<byte> source, in ByteRange idRange, IBufferWriter<byte> sink)
    {
        Utf8StringWriter.Write(sink, " id=\""u8);
        WriteRange(sink, source, idRange);
        Utf8StringWriter.WriteByte(sink, (byte)'"');
    }

    /// <summary>Emits <c>" class=\"...\""</c> joining <paramref name="existingValue"/> (when non-empty) with <paramref name="classRanges"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="existingValue">Existing class value range (zero-length when no existing class attribute).</param>
    /// <param name="classRanges">New class ranges to append.</param>
    /// <param name="sink">UTF-8 sink.</param>
    private static void EmitClassAttr(
        ReadOnlySpan<byte> source,
        in ByteRange existingValue,
        in ReadOnlySpan<ByteRange> classRanges,
        IBufferWriter<byte> sink)
    {
        Utf8StringWriter.Write(sink, " class=\""u8);
        var wrote = false;
        if (!existingValue.IsEmpty)
        {
            var existing = source.Slice(existingValue.Start, existingValue.Length);
            if (existing.IndexOf((byte)'"') < 0)
            {
                sink.Write(existing);
            }
            else
            {
                // A single-quoted source value can contain double quotes.
                HtmlEscape.EscapeText(existing, sink);
            }

            wrote = true;
        }

        for (var i = 0; i < classRanges.Length; i++)
        {
            if (wrote)
            {
                Utf8StringWriter.WriteByte(sink, (byte)' ');
            }

            WriteRange(sink, source, classRanges[i]);
            wrote = true;
        }

        Utf8StringWriter.WriteByte(sink, (byte)'"');
    }

    /// <summary>Emits <c>" key=\"value\""</c> with attribute-value escape (<c>&amp;</c> / <c>"</c>).</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="kv">Key/value range.</param>
    /// <param name="sink">UTF-8 sink.</param>
    private static void EmitKvAttr(ReadOnlySpan<byte> source, in KvRange kv, IBufferWriter<byte> sink)
    {
        Utf8StringWriter.WriteByte(sink, (byte)' ');
        WriteRange(sink, source, kv.Key);
        if (kv.Value.Start is NoOffset)
        {
            return;
        }

        Utf8StringWriter.Write(sink, "=\""u8);
        HtmlEscape.EscapeAttribute(source.Slice(kv.Value.Start, kv.Value.Length), sink);
        Utf8StringWriter.WriteByte(sink, (byte)'"');
    }

    /// <summary>Writes the slice <paramref name="range"/> of <paramref name="source"/> into <paramref name="sink"/>.</summary>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="source">Source span.</param>
    /// <param name="range">Range into <paramref name="source"/>.</param>
    private static void WriteRange(IBufferWriter<byte> sink, ReadOnlySpan<byte> source, in ByteRange range)
    {
        if (range.Length is 0)
        {
            return;
        }

        Utf8StringWriter.Write(sink, source.Slice(range.Start, range.Length));
    }

    /// <summary>Matches the opener portion (up to and including the colon-or-whitespace after the brace) at or just after <paramref name="p"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="p">Candidate offset.</param>
    /// <param name="afterOpener">Offset just past the matched opener bytes.</param>
    /// <returns>True when a recognized opener shape was found.</returns>
    private static bool TryMatchOpener(ReadOnlySpan<byte> source, int p, out int afterOpener)
    {
        afterOpener = NoOffset;
        var afterWs = AsciiByteHelpers.SkipWhitespace(source, p);
        if (afterWs + 1 >= source.Length || source[afterWs] is not (byte)'{')
        {
            return false;
        }

        var afterBrace = afterWs + 1;
        var nextByte = source[afterBrace];

        switch (nextByte)
        {
            case (byte)':':
                {
                    afterOpener = afterBrace + 1;
                    return true;
                }

            // {#id …} / {.class …} — python-markdown attr_list shorthand with no leading whitespace.
            case (byte)'#' or (byte)'.':
                {
                    afterOpener = afterBrace;
                    return true;
                }
        }

        // {key=value …} — mkdocs-material shorthand for image / link attribute attachment.
        if (IsAttrNameStart(nextByte))
        {
            afterOpener = afterBrace;
            return true;
        }

        if (!AsciiByteHelpers.IsAsciiWhitespace(nextByte) || !LooksLikeAttrListInner(source, afterBrace))
        {
            return false;
        }

        afterOpener = afterBrace;
        return true;
    }

    /// <summary>Returns true when <paramref name="b"/> is a recognized post-<c>{</c> lead byte for an attr-list opener.</summary>
    /// <param name="b">Byte immediately following <c>{</c>.</param>
    /// <returns>True when <paramref name="b"/> is <c>:</c>, <c>#</c>, <c>.</c>, ASCII whitespace, or an attribute-name start byte.</returns>
    private static bool IsRecognizedOpenerLead(byte b) =>
        b is (byte)':' or (byte)'#' or (byte)'.'
        || AsciiByteHelpers.IsAsciiWhitespace(b)
        || IsAttrNameStart(b);

    /// <summary>Returns true when the bytes after <paramref name="p"/> look like attr-list inner content.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="p">Offset just past the opening brace (must already be ASCII whitespace).</param>
    /// <returns>True when an attr-list lead byte follows the post-brace whitespace.</returns>
    /// <remarks>The lead byte must be one of <c>}</c> (empty marker), <c>.</c>, <c>#</c>, or an attribute-name start byte. Rules out incidental <c>{ </c> usage in code blocks / templates.</remarks>
    private static bool LooksLikeAttrListInner(ReadOnlySpan<byte> source, int p)
    {
        var afterInnerWs = AsciiByteHelpers.SkipWhitespace(source, p);
        if (afterInnerWs >= source.Length)
        {
            return false;
        }

        var lead = source[afterInnerWs];
        return lead is (byte)'}' or (byte)'.' or (byte)'#' || IsAttrNameStart(lead);
    }

    /// <summary>Locates the closing <c>}</c> balancing the opener before <paramref name="offset"/> while skipping quoted values and nested brace pairs.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">First byte inside the marker.</param>
    /// <returns>Offset of the matching closing <c>}</c>, or <see cref="NoOffset"/> when unclosed or interrupted by an HTML tag.</returns>
    private static int FindMatchingCloseBrace(ReadOnlySpan<byte> source, int offset)
    {
        var depth = 1;
        byte activeQuote = 0;
        for (var i = offset; i < source.Length; i++)
        {
            var current = source[i];
            if (activeQuote != 0)
            {
                if (current == activeQuote)
                {
                    activeQuote = 0;
                }

                continue;
            }

            switch (current)
            {
                case (byte)'"' or (byte)'\'':
                    {
                        activeQuote = current;
                        continue;
                    }

                case (byte)'<':
                    {
                        return NoOffset;
                    }

                case (byte)'{':
                    {
                        depth++;
                        continue;
                    }

                case (byte)'}':
                    {
                        depth--;
                        if (depth is 0)
                        {
                            return i;
                        }

                        continue;
                    }
            }
        }

        return NoOffset;
    }

    /// <summary>Trims trailing whitespace bytes from a range.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="start">Start offset (inclusive).</param>
    /// <param name="end">End offset (exclusive).</param>
    /// <returns>End offset trimmed of trailing whitespace.</returns>
    private static int TrimTrailingWhitespace(ReadOnlySpan<byte> source, int start, int end)
    {
        var p = end;
        while (p > start && AsciiByteHelpers.IsAsciiWhitespace(source[p - 1]))
        {
            p--;
        }

        return p;
    }

    /// <summary>True when <paramref name="b"/> is a valid attribute-name start byte (ASCII letter, underscore, colon).</summary>
    /// <param name="b">Candidate byte.</param>
    /// <returns>True when valid.</returns>
    private static bool IsAttrNameStart(byte b) =>
        char.IsAsciiLetter((char)b) || b is (byte)'_' or (byte)':';

    /// <summary>True when <paramref name="b"/> is a valid attribute-name continuation byte (letters, digits, underscore, colon, dot, dash).</summary>
    /// <param name="b">Candidate byte.</param>
    /// <returns>True when valid.</returns>
    private static bool IsAttrNameContinue(byte b) =>
        char.IsAsciiLetterOrDigit((char)b) || b is (byte)'_' or (byte)':' or (byte)'.' or (byte)'-';

    /// <summary>Stack-local key/value range for one attr-list kv pair — both sides are offsets into the source span.</summary>
    /// <param name="Key">Key range.</param>
    /// <param name="Value">Value range; sentinel start signals a bare flag attribute.</param>
    private readonly record struct KvRange(ByteRange Key, ByteRange Value);

    /// <summary>Stack-allocated parse buffers and emit flags for one <c>EmitMerged</c> call.</summary>
    private ref struct AttrListBuffers
    {
        /// <summary>Initializes a new instance of the <see cref="AttrListBuffers"/> struct.</summary>
        /// <param name="classBuffer">Backing storage for parsed <c>.class</c> tokens.</param>
        /// <param name="attributeBuffer">Backing storage for parsed <c>key=value</c> pairs.</param>
        /// <param name="emittedAttributes">Flags indicating attributes emitted as overrides.</param>
        public AttrListBuffers(in Span<ByteRange> classBuffer, in Span<KvRange> attributeBuffer, in Span<bool> emittedAttributes)
        {
            ClassBuffer = classBuffer;
            KvBuffer = attributeBuffer;
            KvEmitted = emittedAttributes;
            IdRange = new(NoOffset, 0);
            ClassCount = 0;
            KvCount = 0;
            IdEmitted = false;
            ClassEmitted = false;
        }

        /// <summary>Gets or sets the parsed <c>#id</c> token range; sentinel start when absent.</summary>
        public ByteRange IdRange { get; set; }

        /// <summary>Gets the backing storage for parsed <c>.class</c> tokens.</summary>
        public readonly Span<ByteRange> ClassBuffer { get; }

        /// <summary>Gets or sets the count of populated entries in <see cref="ClassBuffer"/>.</summary>
        public int ClassCount { get; set; }

        /// <summary>Gets the backing storage for parsed <c>key=value</c> pairs.</summary>
        public readonly Span<KvRange> KvBuffer { get; }

        /// <summary>Gets or sets the count of populated entries in <see cref="KvBuffer"/>.</summary>
        public int KvCount { get; set; }

        /// <summary>Gets the per-kv "already emitted as override" flag span, parallel to <see cref="KvBuffer"/>.</summary>
        public readonly Span<bool> KvEmitted { get; }

        /// <summary>Gets or sets a value indicating whether the id override has already replaced an existing <c>id</c> attribute.</summary>
        public bool IdEmitted { get; set; }

        /// <summary>Gets or sets a value indicating whether the class override has already replaced an existing <c>class</c> attribute.</summary>
        public bool ClassEmitted { get; set; }

        /// <summary>Gets the populated slice of class-token ranges.</summary>
        public readonly ReadOnlySpan<ByteRange> Classes => ClassBuffer[..ClassCount];

        /// <summary>Gets the populated slice of kv-pair ranges.</summary>
        public readonly ReadOnlySpan<KvRange> Kvs => KvBuffer[..KvCount];

        /// <summary>Appends one class-token range, silently dropping when the buffer is full or the range is empty.</summary>
        /// <param name="range">Token range.</param>
        public void AppendClass(in ByteRange range)
        {
            if (range.Length is 0 || ClassCount >= ClassBuffer.Length)
            {
                return;
            }

            ClassBuffer[ClassCount] = range;
            ClassCount++;
        }

        /// <summary>Appends one kv pair, silently dropping when the key is empty or the buffer is full.</summary>
        /// <param name="key">Key range.</param>
        /// <param name="value">Value range.</param>
        public void AppendKv(in ByteRange key, in ByteRange value)
        {
            if (key.Length is 0 || KvCount >= KvBuffer.Length)
            {
                return;
            }

            KvBuffer[KvCount] = new(key, value);
            KvCount++;
        }
    }
}
