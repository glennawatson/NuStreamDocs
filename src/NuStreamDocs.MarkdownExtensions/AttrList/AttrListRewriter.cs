// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.MarkdownExtensions.AttrList.Bytes;

namespace NuStreamDocs.MarkdownExtensions.AttrList;

/// <summary>
/// HTML post-pass that lifts <c>{: ... }</c> tokens out of the rendered HTML and onto attributes
/// on the matching opening tag. Handles paired-inline, void-inline, and block patterns.
/// </summary>
internal static class AttrListRewriter
{
    /// <summary>Delegate matching the byte-level scanner signature for one of the three passes.</summary>
    /// <param name="source">UTF-8 source span.</param>
    /// <param name="sink">UTF-8 sink.</param>
    /// <returns>True when at least one rewrite happened.</returns>
    private delegate bool ByteStage(scoped ReadOnlySpan<byte> source, ref AttrListStageOutput sink);

    /// <summary>Returns true when <paramref name="html"/> may contain an attr-list marker.</summary>
    /// <param name="html">Page HTML span.</param>
    /// <returns>True when at least one recognized opener byte-sequence is present.</returns>
    internal static bool NeedsRewrite(ReadOnlySpan<byte> html) =>
        html.IndexOf("{:"u8) >= 0
        || html.IndexOf("{ "u8) >= 0
        || html.IndexOf("{#"u8) >= 0
        || html.IndexOf("{."u8) >= 0
        || ContainsBraceBareKeyShorthand(html);

    /// <summary>Rewrites every block- and inline-level attr-list token in <paramref name="html"/> directly into <paramref name="sink"/>.</summary>
    /// <param name="html">Page HTML span.</param>
    /// <param name="sink">UTF-8 sink the rewritten HTML is encoded into.</param>
    internal static void RewriteInto(ReadOnlySpan<byte> html, IBufferWriter<byte> sink)
    {
        if (html.IsEmpty)
        {
            return;
        }

        // Every marker and every decodable quote entity sits inside a brace pair.
        if (html.IndexOf((byte)'{') < 0)
        {
            Utf8StringWriter.Write(sink, html, hasContinuation: false);
            return;
        }

        AttrListStageOutput spare = default;
        AttrListStageOutput used = default;
        try
        {
            scoped ReadOnlySpan<byte> current = html;
            if (TryDecodeQuoteEntitiesInBraces(html, ref spare))
            {
                spare.SwapRental(ref used);
                current = used.WrittenSpan;
            }

            if (RunStage(current, ref spare, ref used, InlinePairedAttrListBytes.RewriteInto))
            {
                current = used.WrittenSpan;
            }

            if (RunStage(current, ref spare, ref used, InlineVoidAttrListBytes.RewriteInto))
            {
                current = used.WrittenSpan;
            }

            if (!BlockAttrListBytes.RewriteInto(current, sink))
            {
                Utf8StringWriter.Write(sink, current, hasContinuation: false);
            }
        }
        finally
        {
            spare.Dispose();
            used.Dispose();
        }
    }

    /// <summary>True when <paramref name="html"/> contains a <c>{</c> immediately followed by an ASCII letter or underscore — the bare-key shorthand <c>{width=…}</c>.</summary>
    /// <param name="html">Page HTML span.</param>
    /// <returns>True on at least one match.</returns>
    private static bool ContainsBraceBareKeyShorthand(ReadOnlySpan<byte> html)
    {
        for (var i = html.IndexOf((byte)'{'); i >= 0 && i + 1 < html.Length;)
        {
            var b = html[i + 1];
            if (char.IsAsciiLetter((char)b) || b is (byte)'_')
            {
                return true;
            }

            var rest = html[(i + 1)..].IndexOf((byte)'{');
            if (rest < 0)
            {
                return false;
            }

            i += rest + 1;
        }

        return false;
    }

    /// <summary>Normalizes the quote entities emitted by the Markdown renderer inside braces.</summary>
    /// <param name="html">Source HTML.</param>
    /// <param name="output">Receives the decoded HTML when at least one entity is rewritten.</param>
    /// <returns>True when the destination contains decoded HTML.</returns>
    private static bool TryDecodeQuoteEntitiesInBraces(ReadOnlySpan<byte> html, ref AttrListStageOutput output)
    {
        var braceDepth = 0;
        var quote = FindQuoteEntity(html, 0, ref braceDepth, out var length);
        if (quote < 0)
        {
            return false;
        }

        var writer = output.GetWriter(html.Length);
        var emitted = 0;
        do
        {
            Utf8StringWriter.Write(writer, html[emitted..quote], hasContinuation: true);
            writer.Write("\""u8);
            emitted = quote + length;
            quote = FindQuoteEntity(html, emitted, ref braceDepth, out length);
        }
        while (quote >= 0);

        Utf8StringWriter.Write(writer, html[emitted..], hasContinuation: false);
        return true;
    }

    /// <summary>Finds a quote entity inside a balanced brace region.</summary>
    /// <param name="html">Source HTML.</param>
    /// <param name="cursor">Offset to start searching at.</param>
    /// <param name="braceDepth">Current nesting depth of open braces at <paramref name="cursor"/>.</param>
    /// <param name="length">Entity length on success.</param>
    /// <returns>Offset of the next quote entity, or -1.</returns>
    private static int FindQuoteEntity(ReadOnlySpan<byte> html, int cursor, ref int braceDepth, out int length)
    {
        while (cursor < html.Length)
        {
            if (braceDepth is 0)
            {
                var start = html[cursor..].IndexOf((byte)'{');
                if (start < 0)
                {
                    break;
                }

                cursor += start + 1;
                braceDepth = 1;
            }

            var next = html[cursor..].IndexOfAny((byte)'{', (byte)'}', (byte)'&');
            if (next < 0)
            {
                break;
            }

            cursor += next;
            switch (html[cursor])
            {
                case (byte)'{':
                    {
                        braceDepth++;
                        break;
                    }

                case (byte)'}':
                    {
                        braceDepth--;
                        break;
                    }

                default:
                    {
                        length = MatchQuoteEntityLength(html[cursor..]);
                        if (length > 0)
                        {
                            return cursor;
                        }

                        break;
                    }
            }

            cursor++;
        }

        length = 0;
        return -1;
    }

    /// <summary>Returns the byte-length of the quote entity at the start of <paramref name="rest"/>, or <c>0</c> when none matches.</summary>
    /// <param name="rest">Bytes starting at the candidate <c>&amp;</c>.</param>
    /// <returns>Match length (5 or 6) or 0.</returns>
    private static int MatchQuoteEntityLength(ReadOnlySpan<byte> rest)
    {
        if (rest.StartsWith("&quot;"u8))
        {
            return "&quot;"u8.Length;
        }

        if (rest.StartsWith("&#34;"u8))
        {
            return "&#34;"u8.Length;
        }

        return rest.StartsWith("&#x22;"u8) || rest.StartsWith("&#X22;"u8) ? "&#x22;"u8.Length : 0;
    }

    /// <summary>Runs one stage over <paramref name="source"/>, committing its output only when it rewrote something.</summary>
    /// <param name="source">Pipeline source; never aliases the spare buffer.</param>
    /// <param name="spare">Intermediate output available to this stage.</param>
    /// <param name="used">Intermediate output, if any, that holds the source bytes.</param>
    /// <param name="stage">Stage delegate.</param>
    /// <returns>True when <paramref name="used"/> holds the rewritten output.</returns>
    private static bool RunStage(scoped ReadOnlySpan<byte> source, ref AttrListStageOutput spare, ref AttrListStageOutput used, ByteStage stage)
    {
        spare.Reset();
        if (!stage(source, ref spare))
        {
            return false;
        }

        spare.SwapRental(ref used);
        return true;
    }
}
