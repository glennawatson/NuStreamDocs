// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Html;

namespace NuStreamDocs.Highlight;

/// <summary>Drives a <see cref="Lexer"/> over a UTF-8 byte source and writes the classed HTML directly into a UTF-8 sink.</summary>
public static class HighlightEmitter
{
    /// <summary>Output-size multiplier numerator: estimated HTML emit is roughly 5/2 (2.5×) the source length once tokens are span-wrapped.</summary>
    private const int OutputMultiplierNumerator = 5;

    /// <summary>Output-size multiplier denominator (paired with <see cref="OutputMultiplierNumerator"/>).</summary>
    private const int OutputMultiplierDenominator = 2;

    /// <summary>Floor for the pre-grow hint — empty / tiny inputs still need a small block to avoid the very first <c>GetSpan</c> resizing from zero.</summary>
    private const int MinHintBytes = 256;

    /// <summary>Tokenizes <paramref name="source"/> through <paramref name="lexer"/> and writes the classed token stream into <paramref name="writer"/>.</summary>
    /// <param name="lexer">Compiled lexer.</param>
    /// <param name="source">UTF-8 source bytes — accepts a <c>byte[]</c>, an array slice, or any other backing.</param>
    /// <param name="writer">UTF-8 sink.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Emit(Lexer lexer, in ReadOnlyMemory<byte> source, IBufferWriter<byte> writer) =>
        EmitSpan(lexer, source.Span, writer);

    /// <summary>Tokenizes a UTF-8 span and writes the classed token stream.</summary>
    /// <param name="lexer">Compiled lexer.</param>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="writer">UTF-8 sink.</param>
    internal static void EmitSpan(Lexer lexer, ReadOnlySpan<byte> source, IBufferWriter<byte> writer)
    {
        // Pre-grow the writer once based on source length so the per-token GetSpan calls inside
        // EmitFromState never trigger an Array.Resize doubling chain. Output is roughly 2.5× the
        // source for typical highlighted code (span wrappers + entity escapes).
        var hint = !source.IsEmpty
            ? Math.Max(MinHintBytes, source.Length * OutputMultiplierNumerator / OutputMultiplierDenominator)
            : MinHintBytes;
        _ = writer.GetSpan(hint);

        EmitSink sink = new(source, writer);
        lexer.Tokenize(source, ref sink);
    }

    /// <summary>Writes tokens from the source span.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private readonly ref struct EmitSink(ReadOnlySpan<byte> source, IBufferWriter<byte> writer) : Lexer.ITokenSink
    {
        /// <summary>UTF-8 source bytes.</summary>
        private readonly ReadOnlySpan<byte> _source = source;

        /// <inheritdoc/>
        public void OnToken(int offset, int length, TokenClass tokenClass)
        {
            var text = _source.Slice(offset, length);
            var className = TokenClassNames.Css(tokenClass);
            if (className.IsEmpty)
            {
                HtmlEscape.EscapeCode(text, writer);
                return;
            }

            writer.Write("<span class=\""u8);
            writer.Write(className);
            writer.Write("\">"u8);
            HtmlEscape.EscapeCode(text, writer);
            writer.Write("</span>"u8);
        }
    }
}
