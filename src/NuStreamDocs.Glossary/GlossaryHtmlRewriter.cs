// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Glossary;

/// <summary>Rewrites rendered HTML prose to wrap whole-word glossary terms in accessible <c>&lt;abbr&gt;</c> tags outside headings, links, and code.</summary>
internal static class GlossaryHtmlRewriter
{
    /// <summary>Length of a 2-byte heading tag name such as <c>h1</c>.</summary>
    private const int HeadingTagLength = 2;

    /// <summary>Reverse index of <c>/</c> in a self-closing <c>.../&gt;</c> tag.</summary>
    private const int SelfClosingSlashReverseOffset = 2;

    /// <summary>One chain head for each possible initial UTF-8 byte.</summary>
    private const int InitialByteCount = byte.MaxValue + 1;

    /// <summary>Maximum number of term links kept on the stack alongside the chain heads.</summary>
    private const int StackTermLimit = 128;

    /// <summary>Lowercase tag names whose text content must never be auto-linked.</summary>
    private static readonly byte[][] ForbiddenTagNames =
    [
        [.. "a"u8],
        [.. "code"u8],
        [.. "pre"u8],
        [.. "head"u8],
        [.. "script"u8],
        [.. "style"u8],
        [.. "abbr"u8],
    ];

    /// <summary>Checks whether <paramref name="html"/> contains at least one body tag candidate worth scanning.</summary>
    /// <param name="html">Rendered HTML bytes.</param>
    /// <param name="entries">Longest-first glossary entries.</param>
    /// <returns><c>true</c> when entries exist and <paramref name="html"/> is non-empty.</returns>
    internal static bool NeedsRewrite(ReadOnlySpan<byte> html, GlossaryEntry[] entries) =>
        entries.Length > 0 && !html.IsEmpty;

    /// <summary>Rewrites <paramref name="html"/> into <paramref name="output"/>, wrapping matching glossary terms in <c>&lt;abbr&gt;</c> elements.</summary>
    /// <param name="html">Rendered HTML bytes.</param>
    /// <param name="entries">Longest-first glossary entries.</param>
    /// <param name="glossaryBaseUrl">Base URL of the glossary page (for example <c>/glossary/</c>), or empty when disabled.</param>
    /// <param name="firstOccurrenceOnly">When <c>true</c>, wraps each term at most once per page.</param>
    /// <param name="output">Destination buffer.</param>
    internal static void Rewrite(
        ReadOnlySpan<byte> html,
        GlossaryEntry[] entries,
        ReadOnlySpan<byte> glossaryBaseUrl,
        bool firstOccurrenceOnly,
        IBufferWriter<byte> output)
    {
        var length = checked(InitialByteCount + entries.Length);
        int[]? rented = null;
        Span<int> chains = entries.Length <= StackTermLimit
            ? stackalloc int[length]
            : (rented = ArrayPool<int>.Shared.Rent(length));
        try
        {
            TermCandidates candidates = new(entries, chains, firstOccurrenceOnly);
            RewriteHtml(html, glossaryBaseUrl, candidates, output);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<int>.Shared.Return(rented);
            }
        }
    }

    /// <summary>Rewrites eligible prose while preserving markup and excluded elements.</summary>
    /// <param name="html">Rendered HTML.</param>
    /// <param name="glossaryBaseUrl">Optional base URL for glossary links.</param>
    /// <param name="candidates">Terms still eligible on this page.</param>
    /// <param name="output">Destination buffer.</param>
    private static void RewriteHtml(ReadOnlySpan<byte> html, ReadOnlySpan<byte> glossaryBaseUrl, in TermCandidates candidates, IBufferWriter<byte> output)
    {
        var skipDepth = 0;
        var cursor = 0;

        while (cursor < html.Length)
        {
            var openTagOffset = html[cursor..].IndexOf((byte)'<');
            if (openTagOffset < 0)
            {
                WriteSegment(html[cursor..], skipDepth > 0, candidates, glossaryBaseUrl, output);
                break;
            }

            if (openTagOffset > 0)
            {
                WriteSegment(html.Slice(cursor, openTagOffset), skipDepth > 0, candidates, glossaryBaseUrl, output);
                cursor += openTagOffset;
            }

            var tagTail = cursor + 1;
            var closeTagOffset = Utf8HtmlScanner.FindTagEnd(html[tagTail..]);
            if (closeTagOffset < 0)
            {
                output.Write(html[cursor..]);
                break;
            }

            var next = tagTail + closeTagOffset + 1;
            var tagSpan = html[cursor..next];
            UpdateSkipDepth(tagSpan, ref skipDepth);
            output.Write(tagSpan);
            cursor = next;
        }
    }

    /// <summary>Writes a text run, either verbatim (inside skipped tags) or scanning for whole-word glossary terms.</summary>
    /// <param name="text">Plain HTML text slice between tags.</param>
    /// <param name="skip">Whether currently inside a forbidden element.</param>
    /// <param name="candidates">Terms still eligible on this page.</param>
    /// <param name="glossaryBaseUrl">Glossary base URL.</param>
    /// <param name="output">Destination buffer.</param>
    private static void WriteSegment(
        ReadOnlySpan<byte> text,
        bool skip,
        in TermCandidates candidates,
        ReadOnlySpan<byte> glossaryBaseUrl,
        IBufferWriter<byte> output)
    {
        if (skip)
        {
            output.Write(text);
            return;
        }

        var flushed = 0;
        var idx = 0;
        while (idx < text.Length)
        {
            if ((idx == 0 || !IsWordByte(text[idx - 1]))
                && candidates.TryMatch(text[idx..], out var entry))
            {
                output.Write(text.Slice(flushed, idx - flushed));
                WriteAbbrElement(output, text.Slice(idx, entry.Term.Length), entry, glossaryBaseUrl);
                idx += entry.Term.Length;
                flushed = idx;
                continue;
            }

            idx++;
        }

        if (flushed < text.Length)
        {
            output.Write(text[flushed..]);
        }
    }

    /// <summary>Emits <c>&lt;abbr class="nd-glossary-term" tabindex="0" title="..."&gt;...&lt;/abbr&gt;</c>.</summary>
    /// <param name="output">Destination buffer.</param>
    /// <param name="matchedText">Original-case matched text slice.</param>
    /// <param name="entry">Glossary entry metadata.</param>
    /// <param name="glossaryBaseUrl">Optional glossary base URL.</param>
    private static void WriteAbbrElement(
        IBufferWriter<byte> output,
        ReadOnlySpan<byte> matchedText,
        in GlossaryEntry entry,
        ReadOnlySpan<byte> glossaryBaseUrl)
    {
        output.Write("<abbr class=\"nd-glossary-term\" tabindex=\"0\" title=\""u8);
        WriteHtmlAttributeEscaped(output, entry.Definition);
        if (!glossaryBaseUrl.IsEmpty)
        {
            output.Write("\" data-glossary-href=\""u8);
            output.Write(glossaryBaseUrl);
            output.Write("#"u8);
            output.Write(entry.Slug);
        }

        output.Write("\">"u8);
        output.Write(matchedText);
        output.Write("</abbr>"u8);
    }

    /// <summary>Writes <paramref name="value"/> escaping <c>&amp;</c>, <c>"</c>, <c>&lt;</c>, and <c>&gt;</c>.</summary>
    /// <param name="output">Destination buffer.</param>
    /// <param name="value">UTF-8 attribute bytes.</param>
    private static void WriteHtmlAttributeEscaped(IBufferWriter<byte> output, ReadOnlySpan<byte> value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            var b = value[i];
            if (b == (byte)'&')
            {
                output.Write("&amp;"u8);
            }
            else if (b == (byte)'"')
            {
                output.Write("&quot;"u8);
            }
            else if (b == (byte)'<')
            {
                output.Write("&lt;"u8);
            }
            else if (b == (byte)'>')
            {
                output.Write("&gt;"u8);
            }
            else
            {
                var dst = output.GetSpan(1);
                dst[0] = b;
                output.Advance(1);
            }
        }
    }

    /// <summary>Updates <paramref name="skipDepth"/> when entering or leaving a tag whose text must not be auto-linked.</summary>
    /// <param name="tagSpan">Complete <c>&lt;...&gt;</c> tag slice.</param>
    /// <param name="skipDepth">Active nesting counter.</param>
    private static void UpdateSkipDepth(ReadOnlySpan<byte> tagSpan, ref int skipDepth)
    {
        if (IsDeclarationOrSelfClosing(tagSpan))
        {
            return;
        }

        var closing = tagSpan[1] == (byte)'/';
        var nameStart = closing ? HeadingTagLength : 1;
        var nameEnd = nameStart;
        while (IsWordByte(tagSpan[nameEnd]))
        {
            nameEnd++;
        }

        if (!IsSkippedTagName(tagSpan[nameStart..nameEnd]))
        {
            return;
        }

        ApplySkipDelta(closing, ref skipDepth);
    }

    /// <summary>Checks whether <paramref name="tagSpan"/> is a comment, processing instruction, empty bracket pair, or self-closing element.</summary>
    /// <param name="tagSpan">Complete <c>&lt;...&gt;</c> slice.</param>
    /// <returns><c>true</c> when the tag cannot change nesting depth.</returns>
    private static bool IsDeclarationOrSelfClosing(ReadOnlySpan<byte> tagSpan) =>
        tagSpan.Length <= HeadingTagLength
        || tagSpan[1] is (byte)'!' or (byte)'?'
        || tagSpan[^SelfClosingSlashReverseOffset] == (byte)'/';

    /// <summary>Increments or decrements <paramref name="skipDepth"/> for a matched forbidden element.</summary>
    /// <param name="closing"><c>true</c> for a closing tag.</param>
    /// <param name="skipDepth">Current skip depth.</param>
    private static void ApplySkipDelta(bool closing, ref int skipDepth)
    {
        if (!closing)
        {
            skipDepth++;
            return;
        }

        if (skipDepth > 0)
        {
            skipDepth--;
        }
    }

    /// <summary>Checks whether <paramref name="tagName"/> is a heading, code, anchor, script, style, head, or abbr element.</summary>
    /// <param name="tagName">Element name slice.</param>
    /// <returns><c>true</c> when prose inside this element must not be wrapped.</returns>
    private static bool IsSkippedTagName(ReadOnlySpan<byte> tagName)
    {
        if (tagName.Length == HeadingTagLength
            && AsciiByteHelpers.ToAsciiLowerByte(tagName[0]) == (byte)'h'
            && tagName[1] is >= (byte)'1' and <= (byte)'6')
        {
            return true;
        }

        for (var i = 0; i < ForbiddenTagNames.Length; i++)
        {
            if (AsciiEqualsIgnoreCase(tagName, ForbiddenTagNames[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks whether <paramref name="b"/> is an ASCII word character.</summary>
    /// <param name="b">Candidate byte.</param>
    /// <returns><c>true</c> for ASCII letters, digits, or underscore.</returns>
    private static bool IsWordByte(byte b) =>
        AsciiByteHelpers.IsAsciiLetter(b) || AsciiByteHelpers.IsAsciiDigit(b) || b == (byte)'_';

    /// <summary>Compares equal-length spans ASCII case-insensitively.</summary>
    /// <param name="left">Candidate span.</param>
    /// <param name="right">Target span.</param>
    /// <returns><c>true</c> when equal ignoring ASCII case.</returns>
    private static bool AsciiEqualsIgnoreCase(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var i = 0; i < left.Length; i++)
        {
            if (AsciiByteHelpers.ToAsciiLowerByte(left[i]) != AsciiByteHelpers.ToAsciiLowerByte(right[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Indexes this page's eligible terms by their first byte without changing their priority.</summary>
    private readonly ref struct TermCandidates
    {
        /// <summary>Entries in matching priority order.</summary>
        private readonly GlossaryEntry[] _entries;

        /// <summary>First entry per initial byte, followed by one next-entry index per term.</summary>
        private readonly Span<int> _chains;

        /// <summary>Whether matching removes the term from its chain.</summary>
        private readonly bool _firstOnly;

        /// <summary>Initializes a new instance of the <see cref="TermCandidates"/> struct.</summary>
        /// <param name="entries">Longest-first glossary entries.</param>
        /// <param name="chains">Page-local storage for heads and links.</param>
        /// <param name="firstOnly">Whether to consume each term after its first match.</param>
        public TermCandidates(GlossaryEntry[] entries, Span<int> chains, bool firstOnly)
        {
            _entries = entries;
            _chains = chains;
            _firstOnly = firstOnly;
            chains[..InitialByteCount].Fill(-1);

            // Prepending in reverse keeps the supplied order even for terms with a shared prefix.
            for (var i = entries.Length - 1; i >= 0; i--)
            {
                var term = entries[i].Term;
                if (term.Length == 0)
                {
                    continue;
                }

                var initial = AsciiByteHelpers.ToAsciiLowerByte(term[0]);
                chains[InitialByteCount + i] = chains[initial];
                chains[initial] = i;
            }
        }

        /// <summary>Matches the first eligible whole term at the start of a nonempty run.</summary>
        /// <param name="text">Text after a word boundary.</param>
        /// <param name="entry">The matched entry, when present.</param>
        /// <returns>Whether a term matched.</returns>
        public bool TryMatch(ReadOnlySpan<byte> text, out GlossaryEntry entry)
        {
            var slot = (int)AsciiByteHelpers.ToAsciiLowerByte(text[0]);
            for (var index = _chains[slot]; index >= 0; index = _chains[slot])
            {
                var nextSlot = InitialByteCount + index;
                var candidate = _entries[index];
                var term = candidate.Term;
                if (term.Length <= text.Length
                    && (term.Length == text.Length || !IsWordByte(text[term.Length]))
                    && AsciiEqualsIgnoreCase(text[..term.Length], term))
                {
                    if (_firstOnly)
                    {
                        _chains[slot] = _chains[nextSlot];
                    }

                    entry = candidate;
                    return true;
                }

                slot = nextSlot;
            }

            entry = default;
            return false;
        }
    }
}
