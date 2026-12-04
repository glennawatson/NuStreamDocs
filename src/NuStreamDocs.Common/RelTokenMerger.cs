// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;

namespace NuStreamDocs.Common;

/// <summary>Merges whitespace-separated <c>rel</c> tokens and normalizes their separators.</summary>
public static class RelTokenMerger
{
    /// <summary>Emits <paramref name="existing"/> followed by any tokens from <paramref name="extra"/> that aren't already present, normalizing to single-space separators.</summary>
    /// <param name="existing">Current <c>rel</c> value (may contain irregular whitespace).</param>
    /// <param name="extra">Extra tokens to merge in.</param>
    /// <param name="sink">UTF-8 sink that receives the merged token list.</param>
    public static void MergeInto(ReadOnlySpan<byte> existing, ReadOnlySpan<byte> extra, IBufferWriter<byte> sink)
    {
        var remaining = existing;
        var hasOutput = false;
        while (ReadToken(ref remaining) is [_, ..] and var token)
        {
            EmitToken(token, sink, !hasOutput);
            hasOutput = true;
        }

        remaining = extra;
        while (!remaining.IsEmpty)
        {
            var prefixLength = extra.Length - remaining.Length;
            var token = ReadToken(ref remaining);
            if (token.IsEmpty || ContainsToken(existing, token) || ContainsToken(extra[..prefixLength], token))
            {
                continue;
            }

            EmitToken(token, sink, !hasOutput);
            hasOutput = true;
        }
    }

    /// <summary>Reads the next whitespace-separated token and advances past it.</summary>
    /// <param name="source">Remaining input.</param>
    /// <returns>The next token, or an empty span at the end of input.</returns>
    private static ReadOnlySpan<byte> ReadToken(ref ReadOnlySpan<byte> source)
    {
        var start = AsciiByteHelpers.SkipWhitespace(source, 0);
        var end = start;
        while (end < source.Length && !AsciiByteHelpers.IsAsciiWhitespace(source[end]))
        {
            end++;
        }

        var token = source[start..end];
        source = source[end..];
        return token;
    }

    /// <summary>Checks whether the source includes a token using ASCII case-insensitive matching.</summary>
    /// <param name="source">Whitespace-separated tokens.</param>
    /// <param name="candidate">Token to match.</param>
    /// <returns>True when the token occurs in the source.</returns>
    private static bool ContainsToken(ReadOnlySpan<byte> source, ReadOnlySpan<byte> candidate)
    {
        while (ReadToken(ref source) is [_, ..] and var token)
        {
            if (AsciiByteHelpers.CompareIgnoreAsciiCase(token, candidate) is 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Writes <paramref name="token"/> into <paramref name="sink"/>, prepending a single-byte space when not the first emit.</summary>
    /// <param name="token">Token bytes.</param>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="isFirst">Whether this is the first token overall.</param>
    private static void EmitToken(ReadOnlySpan<byte> token, IBufferWriter<byte> sink, bool isFirst)
    {
        var prefix = isFirst ? 0 : 1;
        var dst = sink.GetSpan(token.Length + prefix);
        if (!isFirst)
        {
            dst[0] = (byte)' ';
        }

        token.CopyTo(dst[prefix..]);
        sink.Advance(token.Length + prefix);
    }
}
