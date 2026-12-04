// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;

namespace NuStreamDocs.Highlight.Tests;

/// <summary>Test-only extensions sharing the lex+emit-and-decode flow across the lexer tests.</summary>
internal static class LexerTestExtensions
{
    /// <summary>Extension members for <c>Lexer</c>.</summary>
    /// <param name="lexer">Configured lexer.</param>
    extension(Lexer lexer)
    {
        /// <summary>Tokenizes <paramref name="source"/> through <paramref name="lexer"/>, emits the classed HTML, and decodes the UTF-8 result back to a <see cref="string"/> for assertions.</summary>
        /// <param name="source">Source as UTF-8 bytes.</param>
        /// <returns>Rendered HTML.</returns>
        internal string Render(ReadOnlySpan<byte> source)
        {
            ArrayBufferWriter<byte> sink = new();
            HighlightEmitter.Emit(lexer, source.ToArray(), sink);
            return Encoding.UTF8.GetString(sink.WrittenSpan);
        }

        /// <summary>Gets the first token emitted by the lexer.</summary>
        /// <param name="source">Non-empty source text.</param>
        /// <returns>First token contents and classification.</returns>
        internal (string Text, TokenClass Class) FirstToken(string source)
        {
            var bytes = Encoding.UTF8.GetBytes(source);
            FirstTokenSink sink = default;
            lexer.Tokenize(bytes, ref sink);
            return (Encoding.UTF8.GetString(bytes.AsSpan(0, sink.Length)), sink.Class);
        }
    }

    /// <summary>Captures the first token without depending on HTML classes.</summary>
    private struct FirstTokenSink : Lexer.ITokenSink
    {
        /// <summary>Gets the byte length of the first token.</summary>
        public int Length { get; private set; }

        /// <summary>Gets the classification of the first token.</summary>
        public TokenClass Class { get; private set; }

        /// <inheritdoc/>
        public void OnToken(int offset, int length, TokenClass tokenClass)
        {
            if (offset is not 0)
            {
                return;
            }

            Length = length;
            Class = tokenClass;
        }
    }
}
