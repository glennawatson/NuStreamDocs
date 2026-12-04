// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.Html;

namespace NuStreamDocs.Markdown;

/// <summary>Recognizes CommonMark URI and email autolinks.</summary>
internal static class AutoLink
{
    /// <summary>Less-than byte.</summary>
    private const byte Lt = (byte)'<';

    /// <summary>Greater-than byte.</summary>
    private const byte Gt = (byte)'>';

    /// <summary>Colon byte.</summary>
    private const byte Colon = (byte)':';

    /// <summary>At-sign byte separating an email local part from its domain.</summary>
    private const byte At = (byte)'@';

    /// <summary>ASCII delete control byte.</summary>
    private const byte AsciiDelete = 0x7F;

    /// <summary>Minimum scheme name length per CommonMark §6.5.</summary>
    private const int MinSchemeLength = 2;

    /// <summary>Maximum scheme name length per CommonMark §6.5.</summary>
    private const int MaxSchemeLength = 32;

    /// <summary>Maximum email domain label length per CommonMark §6.5.</summary>
    private const int MaxDomainLabelLength = 63;

    /// <summary>Bytes allowed in the local part of an email autolink.</summary>
    private static readonly SearchValues<byte> EmailLocalBytes =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.!#$%&'*+/=?^_`{|}~-"u8);

    /// <summary>Bytes allowed in a domain label of an email autolink.</summary>
    private static readonly SearchValues<byte> DomainLabelBytes =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-"u8);

    /// <summary>Handles an open angle bracket at <paramref name="pos"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="pos">Cursor; advanced past the close bracket on success.</param>
    /// <param name="pendingTextStart">Start of pending text run.</param>
    /// <param name="writer">UTF-8 sink.</param>
    /// <returns>True when an autolink was emitted.</returns>
    internal static bool TryHandle(
        ReadOnlySpan<byte> source,
        ref int pos,
        ref int pendingTextStart,
        IBufferWriter<byte> writer)
    {
        var end = FindEnd(source, pos);
        if (end < 0)
        {
            return false;
        }

        var content = source[(pos + 1)..(end - 1)];
        InlineRenderer.FlushText(source, pendingTextStart, pos, writer);

        Utf8StringWriter.Write(writer, "<a href=\""u8);
        if (!IsAutolink(content))
        {
            Utf8StringWriter.Write(writer, "mailto:"u8);
        }

        HtmlEscape.EscapeText(content, writer);
        Utf8StringWriter.Write(writer, "\">"u8);
        HtmlEscape.EscapeText(content, writer);
        Utf8StringWriter.Write(writer, "</a>"u8);

        pos = end;
        pendingTextStart = pos;
        return true;
    }

    /// <summary>Locates the end of the autolink that starts at <paramref name="pos"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="pos">Cursor at the leading <c>&lt;</c>.</param>
    /// <returns>Exclusive end offset, or -1 when no autolink is recognized.</returns>
    internal static int FindEnd(ReadOnlySpan<byte> source, int pos)
    {
        var closeIndex = FindClose(source, pos + 1);
        if (closeIndex < 0)
        {
            return -1;
        }

        var content = source[(pos + 1)..closeIndex];
        return IsAutolink(content) || IsEmailAddress(content) ? closeIndex + 1 : -1;
    }

    /// <summary>Locates the closing <c>&gt;</c> before any forbidden autolink byte.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="from">First byte to consider.</param>
    /// <returns>Index of the close, or -1.</returns>
    internal static int FindClose(ReadOnlySpan<byte> source, int from)
    {
        for (var i = from; i < source.Length; i++)
        {
            switch (source[i])
            {
                case Gt:
                    return i;
                case <= (byte)' ' or AsciiDelete or Lt:
                    return -1;
            }
        }

        return -1;
    }

    /// <summary>True when <paramref name="content"/> is a plain email address: a local part, one <c>@</c>, and dot-separated alphanumeric or hyphen domain labels.</summary>
    /// <param name="content">Slice between the angle brackets.</param>
    /// <returns>True when the slice is an email address.</returns>
    internal static bool IsEmailAddress(ReadOnlySpan<byte> content)
    {
        var at = content.IndexOf(At);
        if (at < 1 || content[..at].IndexOfAnyExcept(EmailLocalBytes) >= 0)
        {
            return false;
        }

        var domain = content[(at + 1)..];
        var labelStart = 0;
        for (var i = 0; i <= domain.Length; i++)
        {
            if (i < domain.Length && domain[i] is not (byte)'.')
            {
                continue;
            }

            if (!IsDomainLabel(domain[labelStart..i]))
            {
                return false;
            }

            labelStart = i + 1;
        }

        return true;
    }

    /// <summary>True when <paramref name="content"/> is a CommonMark URI autolink.</summary>
    /// <param name="content">Slice between the angle brackets, after checking for forbidden bytes.</param>
    /// <returns>True when the slice has the form <c>scheme:rest</c>.</returns>
    internal static bool IsAutolink(ReadOnlySpan<byte> content)
    {
        var colon = content.IndexOf(Colon);
        if (colon is < MinSchemeLength or > MaxSchemeLength)
        {
            return false;
        }

        if (!AsciiByteHelpers.IsAsciiLetter(content[0]))
        {
            return false;
        }

        for (var i = 1; i < colon; i++)
        {
            var b = content[i];
            if (!AsciiByteHelpers.IsAsciiLetter(b) && !AsciiByteHelpers.IsAsciiDigit(b)
                && b is not ((byte)'+' or (byte)'-' or (byte)'.'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True when <paramref name="label"/> is a non-empty run of letters, digits and inner hyphens.</summary>
    /// <param name="label">One dot-separated domain label.</param>
    /// <returns>True for a valid label.</returns>
    private static bool IsDomainLabel(ReadOnlySpan<byte> label) =>
        label.Length is > 0 and <= MaxDomainLabelLength
        && label[0] is not (byte)'-'
        && label[^1] is not (byte)'-'
        && label.IndexOfAnyExcept(DomainLabelBytes) < 0;
}
