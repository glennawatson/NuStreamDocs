// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.Markdown;
using NuStreamDocs.Markdown.Common;

namespace NuStreamDocs.MarkdownExtensions.Footnotes;

/// <summary>Rewrites <c>[^id]</c> references and <c>[^id]: definition</c> blocks into linked superscripts and a trailing <c>&lt;section class="footnotes"&gt;</c>.</summary>
internal static class FootnotesRewriter
{
    /// <summary>Length of the <c>"[^"</c> reference prefix.</summary>
    private const int ReferencePrefixLength = 2;

    /// <summary>Number of definitions a small document can track without renting storage.</summary>
    private const int InlineDefinitionCapacity = 8;

    /// <summary>Rewrites <paramref name="source"/> into <paramref name="writer"/>.</summary>
    /// <param name="source">UTF-8 markdown bytes.</param>
    /// <param name="writer">UTF-8 sink.</param>
    internal static void Rewrite(ReadOnlySpan<byte> source, IBufferWriter<byte> writer)
    {
        Span<Definition> inline = stackalloc Definition[InlineDefinitionCapacity];
        DefinitionBuffer defs = new(inline);
        try
        {
            CollectAndStripDefs(source, ref defs, writer);
            if (defs.Count is not 0)
            {
                EmitSection(source, defs.Written, writer);
            }
        }
        finally
        {
            defs.Dispose();
        }
    }

    /// <summary>Walks <paramref name="source"/>, collecting definitions and rewriting references. Code spans pass through verbatim.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="defs">Definition list populated in encounter order.</param>
    /// <param name="writer">UTF-8 sink for the body output.</param>
    private static void CollectAndStripDefs(
        ReadOnlySpan<byte> source,
        scoped ref DefinitionBuffer defs,
        IBufferWriter<byte> writer)
    {
        var i = 0;
        while (i < source.Length)
        {
            if (TrySkipCodeSpan(source, i, writer, out var afterCode))
            {
                i = afterCode;
                continue;
            }

            if (TryConsumeDefinition(source, i, ref defs, out var afterDef))
            {
                i = afterDef;
                continue;
            }

            if (TryEmitInlineReference(source, i, ref defs, writer, out var afterRef))
            {
                i = afterRef;
                continue;
            }

            var dest = writer.GetSpan(1);
            dest[0] = source[i];
            writer.Advance(1);
            i++;
        }
    }

    /// <summary>Skips a fenced or inline code span verbatim into <paramref name="writer"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Cursor.</param>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="afterCode">Cursor position past the consumed span on success.</param>
    /// <returns>True when a code span was consumed.</returns>
    private static bool TrySkipCodeSpan(
        ReadOnlySpan<byte> source,
        int offset,
        IBufferWriter<byte> writer,
        out int afterCode)
    {
        if (MarkdownCodeScanner.AtLineStart(source, offset)
            && MarkdownCodeScanner.TryConsumeFence(source, offset, out var fenceEnd))
        {
            writer.Write(source[offset..fenceEnd]);
            afterCode = fenceEnd;
            return true;
        }

        if (source[offset] == (byte)'`')
        {
            var inlineEnd = MarkdownCodeScanner.ConsumeInlineCode(source, offset);
            writer.Write(source[offset..inlineEnd]);
            afterCode = inlineEnd;
            return true;
        }

        afterCode = offset;
        return false;
    }

    /// <summary>Tries to consume a <c>[^id]: definition</c> block at the line-start position <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Cursor.</param>
    /// <param name="defs">Definition accumulator (mutated on success).</param>
    /// <param name="afterDef">Cursor position past the consumed block on success.</param>
    /// <returns>True when a definition was consumed.</returns>
    private static bool TryConsumeDefinition(
        ReadOnlySpan<byte> source,
        int offset,
        scoped ref DefinitionBuffer defs,
        out int afterDef)
    {
        afterDef = offset;
        if (!MarkdownCodeScanner.AtLineStart(source, offset)
            || !TryParseDefinition(
                source,
                offset,
                out var idStart,
                out var idLen,
                out var bodyStart,
                out var bodyEnd,
                out var blockEnd))
        {
            return false;
        }

        var idRange = idStart..(idStart + idLen);
        var body = bodyStart..bodyEnd;
        var index = IndexOf(source, defs.Written, source[idRange]);
        if (index < 0)
        {
            defs.Add(new(idRange, body, false));
        }
        else if (defs[index].Body.Equals(default))
        {
            defs[index] = defs[index] with { Body = body };
        }

        afterDef = blockEnd;
        return true;
    }

    /// <summary>Tries to emit an inline <c>[^id]</c> reference at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Cursor.</param>
    /// <param name="defs">Known definitions / forward placeholders.</param>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="afterRef">Cursor position past the consumed reference on success.</param>
    /// <returns>True when a reference was emitted.</returns>
    private static bool TryEmitInlineReference(
        ReadOnlySpan<byte> source,
        int offset,
        scoped ref DefinitionBuffer defs,
        IBufferWriter<byte> writer,
        out int afterRef)
    {
        afterRef = offset;
        if (source[offset] != (byte)'['
            || offset + 1 >= source.Length
            || source[offset + 1] != (byte)'^'
            || !TryParseInlineRef(source, offset, out var refIdStart, out var refIdLen, out var refEnd))
        {
            return false;
        }

        EmitReference(source, refIdStart..(refIdStart + refIdLen), ref defs, writer);
        afterRef = refEnd;
        return true;
    }

    /// <summary>Tries to parse a <c>[^id]: definition</c> block at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="offset">Candidate line-start offset.</param>
    /// <param name="idStart">Offset of the id token on success.</param>
    /// <param name="idLen">Length of the id token on success.</param>
    /// <param name="bodyStart">Offset of the first definition byte on success.</param>
    /// <param name="bodyEnd">Exclusive end of the definition body on success.</param>
    /// <param name="blockEnd">Exclusive end of the entire block (consumes trailing newline).</param>
    /// <returns>True when a definition block was found.</returns>
    private static bool TryParseDefinition(
        ReadOnlySpan<byte> source,
        int offset,
        out int idStart,
        out int idLen,
        out int bodyStart,
        out int bodyEnd,
        out int blockEnd)
    {
        bodyStart = 0;
        bodyEnd = 0;
        blockEnd = 0;

        if (!TryParseId(source, offset, out idStart, out idLen, out var afterId))
        {
            return false;
        }

        if (afterId + 1 >= source.Length || source[afterId] != (byte)']' || source[afterId + 1] != (byte)':')
        {
            return false;
        }

        var p = afterId + ReferencePrefixLength;
        if (p < source.Length && source[p] == (byte)' ')
        {
            p++;
        }

        bodyStart = p;
        var lineEnd = Utf8LineSpan.LfLineEnd(source, p);
        bodyEnd = bodyStart + AsciiByteHelpers.TrimTrailingNewline(source[bodyStart..lineEnd]).Length;
        blockEnd = lineEnd;
        return true;
    }

    /// <summary>Tries to consume the <c>[^id</c> opener and yields the id slice.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="offset">Candidate offset of <c>[</c>.</param>
    /// <param name="idStart">Offset of the id token on success.</param>
    /// <param name="idLen">Length of the id token on success.</param>
    /// <param name="afterId">Offset of the byte just past the id (typically <c>]</c>).</param>
    /// <returns>True when an id was consumed.</returns>
    private static bool TryParseId(
        ReadOnlySpan<byte> source,
        int offset,
        out int idStart,
        out int idLen,
        out int afterId)
    {
        idStart = 0;
        idLen = 0;
        afterId = 0;
        if (offset + ReferencePrefixLength >= source.Length || source[offset] != (byte)'['
            || source[offset + 1] != (byte)'^')
        {
            return false;
        }

        var p = offset + ReferencePrefixLength;
        idStart = p;
        while (p < source.Length && source[p] != (byte)']' && source[p] != (byte)'\n')
        {
            p++;
        }

        idLen = p - idStart;
        afterId = p;
        return idLen > 0;
    }

    /// <summary>Tries to parse an inline <c>[^id]</c> reference at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="offset">Offset of the leading <c>[</c>.</param>
    /// <param name="idStart">Offset of the id token on success.</param>
    /// <param name="idLen">Length of the id token on success.</param>
    /// <param name="refEnd">Exclusive end of the reference token on success.</param>
    /// <returns>True when an inline reference was found.</returns>
    private static bool TryParseInlineRef(
        ReadOnlySpan<byte> source,
        int offset,
        out int idStart,
        out int idLen,
        out int refEnd)
    {
        idLen = 0;
        refEnd = 0;
        var p = offset + ReferencePrefixLength;
        idStart = p;
        while (p < source.Length && source[p] != (byte)']' && source[p] != (byte)'\n')
        {
            p++;
        }

        if (p >= source.Length || source[p] != (byte)']')
        {
            return false;
        }

        idLen = p - idStart;
        if (idLen is 0)
        {
            return false;
        }

        refEnd = p + 1;
        return true;
    }

    /// <summary>Emits a superscript link to the matching definition (or a one-based ordinal when the id isn't yet known).</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="idRange">Range of the reference identifier.</param>
    /// <param name="defs">Definition list collected so far.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void EmitReference(ReadOnlySpan<byte> source, Range idRange, scoped ref DefinitionBuffer defs, IBufferWriter<byte> writer)
    {
        var id = source[idRange];
        var index = IndexOf(source, defs.Written, id);
        if (index < 0)
        {
            // Forward reference: keep order by registering a placeholder.
            defs.Add(new(idRange, default, false));
            index = defs.Count - 1;
        }

        writer.Write("<sup"u8);
        ref var definition = ref defs[index];
        if (!definition.Referenced)
        {
            writer.Write(" id=\"fnref-"u8);
            writer.Write(id);
            writer.Write("\""u8);
            definition = definition with { Referenced = true };
        }

        writer.Write("><a href=\"#fn-"u8);
        writer.Write(id);
        writer.Write("\">"u8);
        Utf8StringWriter.WriteInt32(writer, index + 1);
        writer.Write("</a></sup>"u8);
    }

    /// <summary>Emits the trailing <c>&lt;section class="footnotes"&gt;</c>.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="defs">Collected definitions.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void EmitSection(ReadOnlySpan<byte> source, ReadOnlySpan<Definition> defs, IBufferWriter<byte> writer)
    {
        writer.Write("\n\n<section class=\"footnotes\">\n<ol>\n"u8);
        for (var i = 0; i < defs.Length; i++)
        {
            var def = defs[i];
            var id = source[def.Id];
            writer.Write("<li id=\"fn-"u8);
            writer.Write(id);
            writer.Write("\">"u8);
            InlineRenderer.Render(source[def.Body], writer);
            if (def.Referenced)
            {
                writer.Write(" <a href=\"#fnref-"u8);
                writer.Write(id);
                writer.Write("\">↩</a>"u8);
            }

            writer.Write("</li>\n"u8);
        }

        writer.Write("</ol>\n</section>\n"u8);
    }

    /// <summary>Linear-search for a definition by id.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="defs">Definition list.</param>
    /// <param name="id">Id bytes to find.</param>
    /// <returns>Index, or -1 when absent.</returns>
    private static int IndexOf(ReadOnlySpan<byte> source, ReadOnlySpan<Definition> defs, ReadOnlySpan<byte> id)
    {
        for (var i = 0; i < defs.Length; i++)
        {
            if (id.SequenceEqual(source[defs[i].Id]))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>One footnote definition record.</summary>
    /// <param name="Id">Range of the identifier in the original source.</param>
    /// <param name="Body">Range of the definition body in the original source.</param>
    /// <param name="Referenced">Whether a reference has emitted its backlink anchor.</param>
    private readonly record struct Definition(Range Id, Range Body, bool Referenced);

    /// <summary>Collects footnote definitions in source order.</summary>
    /// <param name="initial">Storage for small sets of definitions.</param>
    private ref struct DefinitionBuffer(Span<Definition> initial)
    {
        /// <summary>Factor by which a full definition buffer grows.</summary>
        private const int GrowthFactor = 2;

        /// <summary>Storage for the active definitions.</summary>
        private Span<Definition> _items = initial;

        /// <summary>Rented storage for all definitions after inline capacity is exceeded.</summary>
        private Definition[]? _rental;

        /// <summary>Gets the number of collected definitions.</summary>
        public int Count { readonly get; private set; }

        /// <summary>Gets the definitions in source order.</summary>
        public readonly ReadOnlySpan<Definition> Written => _items[..Count];

        /// <summary>Gets the definition at the given position.</summary>
        /// <param name="index">Zero-based definition index.</param>
        public readonly ref Definition this[int index] => ref _items[index];

        /// <summary>Adds a definition to the end.</summary>
        /// <param name="definition">Next definition.</param>
        public void Add(Definition definition)
        {
            if (Count == _items.Length)
            {
                var larger = ArrayPool<Definition>.Shared.Rent(checked(Count * GrowthFactor));
                _items.CopyTo(larger);
                Dispose();
                _rental = larger;
                _items = larger;
            }

            _items[Count] = definition;
            Count++;
        }

        /// <summary>Returns storage held by this buffer.</summary>
        public readonly void Dispose()
        {
            if (_rental is not null)
            {
                ArrayPool<Definition>.Shared.Return(_rental);
            }
        }
    }
}
