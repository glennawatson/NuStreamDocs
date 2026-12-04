// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.ExternalLinks;

/// <summary>Rewrites the opening tag of every external <c>&lt;a&gt;</c> outside <c>&lt;pre&gt;</c> and <c>&lt;code&gt;</c>.</summary>
internal static class ExternalLinkRewriter
{
    /// <summary>Length of the <c>&lt;a</c> open-tag prefix.</summary>
    private const int AnchorOpenLength = 2;

    /// <summary>Length of the <c>&lt;/</c> prefix of a closing tag.</summary>
    private const int CloseTagPrefixLength = 2;

    /// <summary>Length of the <c>&lt;!--</c> comment opener.</summary>
    private const int CommentOpenLength = 4;

    /// <summary>Kinds of tag the scanner reacts to.</summary>
    private enum TagKind
    {
        /// <summary>Any tag the scanner ignores.</summary>
        Other = 0,

        /// <summary>An <c>&lt;a&gt;</c> open tag.</summary>
        Anchor = 1,

        /// <summary>A <c>&lt;pre&gt;</c> or <c>&lt;code&gt;</c> open tag.</summary>
        VerbatimOpen = 2,

        /// <summary>A <c>&lt;/pre&gt;</c> or <c>&lt;/code&gt;</c> close tag.</summary>
        VerbatimClose = 3,

        /// <summary>A <c>&lt;script&gt;</c> or <c>&lt;style&gt;</c> open tag whose body is not markup.</summary>
        RawText = 4,

        /// <summary>An HTML comment.</summary>
        Comment = 5,
    }

    /// <summary>Gets the lowercase <c>a</c> tag name.</summary>
    private static ReadOnlySpan<byte> AnchorName => "a"u8;

    /// <summary>Gets the lowercase <c>pre</c> tag name.</summary>
    private static ReadOnlySpan<byte> PreName => "pre"u8;

    /// <summary>Gets the lowercase <c>code</c> tag name.</summary>
    private static ReadOnlySpan<byte> CodeName => "code"u8;

    /// <summary>Gets the lowercase <c>script</c> tag name.</summary>
    private static ReadOnlySpan<byte> ScriptName => "script"u8;

    /// <summary>Gets the lowercase <c>style</c> tag name.</summary>
    private static ReadOnlySpan<byte> StyleName => "style"u8;

    /// <summary>Gets the <c>href</c> attribute name.</summary>
    private static ReadOnlySpan<byte> HrefName => "href"u8;

    /// <summary>Gets the <c>rel</c> attribute name.</summary>
    private static ReadOnlySpan<byte> RelName => "rel"u8;

    /// <summary>Gets the <c>target</c> attribute name.</summary>
    private static ReadOnlySpan<byte> TargetName => "target"u8;

    /// <summary>Gets the <c>class</c> attribute name.</summary>
    private static ReadOnlySpan<byte> ClassName => "class"u8;

    /// <summary>Gets the <c>_blank</c> target value.</summary>
    private static ReadOnlySpan<byte> BlankTarget => "_blank"u8;

    /// <summary>Gets the attribute written when a link has no <c>target</c>.</summary>
    private static ReadOnlySpan<byte> TargetBlankAttribute => " target=\"_blank\""u8;

    /// <summary>Gets the comment terminator.</summary>
    private static ReadOnlySpan<byte> CommentClose => "-->"u8;

    /// <summary>Gets the markup that opens the hidden label.</summary>
    private static ReadOnlySpan<byte> LabelOpen => "<span class=\"nd-external__label\"> "u8;

    /// <summary>Gets the markup that closes the hidden label.</summary>
    private static ReadOnlySpan<byte> LabelClose => "</span>"u8;

    /// <summary>Gets the page-wide marker of the icon class, written after the link class.</summary>
    private static ReadOnlySpan<byte> IconClassSuffix => " nd-external--icon"u8;

    /// <summary>Returns true when <paramref name="html"/> may hold an absolute link.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <returns>True when the page has an anchor and a URL scheme or protocol-relative marker.</returns>
    internal static bool MayContainExternalLinks(ReadOnlySpan<byte> html) =>
        html.IndexOf("<a "u8) >= 0
        && (html.IndexOf("://"u8) >= 0 || html.IndexOf("=\"//"u8) >= 0 || html.IndexOf("='//"u8) >= 0);

    /// <summary>Copies <paramref name="html"/> to <paramref name="sink"/> with every external link processed.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <param name="options">Rewrite options.</param>
    /// <param name="siteHost">UTF-8 host of the site; empty when unknown.</param>
    /// <param name="sink">UTF-8 sink; untouched when no link changes.</param>
    /// <returns>True when at least one link changed and the output was written.</returns>
    internal static bool RewriteInto(
        ReadOnlySpan<byte> html,
        ExternalLinksOptions options,
        ReadOnlySpan<byte> siteHost,
        IBufferWriter<byte> sink)
    {
        ScanState state = default;
        while (state.Cursor < html.Length)
        {
            var rel = html[state.Cursor..].IndexOf((byte)'<');
            if (rel < 0)
            {
                break;
            }

            var lt = state.Cursor + rel;
            state.Cursor = lt + 1;
            Visit(html, lt, options, siteHost, sink, ref state);
        }

        if (!state.Changed)
        {
            return false;
        }

        sink.Write(html[state.LastEmit..]);
        return true;
    }

    /// <summary>Reacts to the tag that starts at <paramref name="lt"/>.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <param name="lt">Offset of the <c>&lt;</c>.</param>
    /// <param name="options">Rewrite options.</param>
    /// <param name="siteHost">UTF-8 host of the site.</param>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="state">Scan progress.</param>
    private static void Visit(
        ReadOnlySpan<byte> html,
        int lt,
        ExternalLinksOptions options,
        ReadOnlySpan<byte> siteHost,
        IBufferWriter<byte> sink,
        ref ScanState state)
    {
        switch (Classify(html, lt))
        {
            case TagKind.VerbatimOpen:
            {
                state.VerbatimDepth++;
                break;
            }

            case TagKind.VerbatimClose:
            {
                state.VerbatimDepth = Math.Max(0, state.VerbatimDepth - 1);
                break;
            }

            case TagKind.RawText:
            {
                state.Cursor = SkipRawText(html, lt);
                break;
            }

            case TagKind.Comment:
            {
                state.Cursor = SkipComment(html, lt);
                break;
            }

            case TagKind.Anchor when state.VerbatimDepth is 0:
            {
                TryRewriteAnchor(html, lt, options, siteHost, sink, ref state);
                break;
            }

            default:
            {
                break;
            }
        }
    }

    /// <summary>Classifies the tag that starts at <paramref name="lt"/>.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <param name="lt">Offset of the <c>&lt;</c>.</param>
    /// <returns>The tag kind.</returns>
    private static TagKind Classify(ReadOnlySpan<byte> html, int lt)
    {
        if (lt + 1 >= html.Length)
        {
            return TagKind.Other;
        }

        return html[lt + 1] switch
        {
            (byte)'!' => html[lt..].StartsWith("<!--"u8) ? TagKind.Comment : TagKind.Other,
            (byte)'/' => IsVerbatimName(html, lt + CloseTagPrefixLength) ? TagKind.VerbatimClose : TagKind.Other,
            _ => ClassifyOpen(html, lt + 1),
        };
    }

    /// <summary>Classifies the open tag whose name starts at <paramref name="nameStart"/>.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <param name="nameStart">Offset of the first name byte.</param>
    /// <returns>The tag kind.</returns>
    private static TagKind ClassifyOpen(ReadOnlySpan<byte> html, int nameStart)
    {
        if (MatchesName(html, nameStart, AnchorName))
        {
            return TagKind.Anchor;
        }

        if (IsVerbatimName(html, nameStart))
        {
            return TagKind.VerbatimOpen;
        }

        return MatchesName(html, nameStart, ScriptName) || MatchesName(html, nameStart, StyleName)
            ? TagKind.RawText
            : TagKind.Other;
    }

    /// <summary>Returns true when the name at <paramref name="pos"/> is <c>pre</c> or <c>code</c>.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <param name="pos">Offset of the first name byte.</param>
    /// <returns>True for a verbatim element name.</returns>
    private static bool IsVerbatimName(ReadOnlySpan<byte> html, int pos) =>
        MatchesName(html, pos, PreName) || MatchesName(html, pos, CodeName);

    /// <summary>Returns true when the tag name at <paramref name="pos"/> equals <paramref name="lowerName"/> and is not a longer name.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <param name="pos">Offset of the first name byte.</param>
    /// <param name="lowerName">Lowercase tag name.</param>
    /// <returns>True on a whole-name match.</returns>
    private static bool MatchesName(ReadOnlySpan<byte> html, int pos, ReadOnlySpan<byte> lowerName)
    {
        var end = pos + lowerName.Length;
        return AsciiByteHelpers.StartsWithIgnoreAsciiCase(html, pos, lowerName)
               && (end >= html.Length || !AsciiByteHelpers.IsAsciiSlugByte(html[end]));
    }

    /// <summary>Finds the next closing tag named <paramref name="lowerName"/>.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <param name="from">Offset to search from.</param>
    /// <param name="lowerName">Lowercase tag name.</param>
    /// <returns>Offset of the <c>&lt;</c> of the closing tag, or <c>-1</c>.</returns>
    private static int FindClosingTag(ReadOnlySpan<byte> html, int from, ReadOnlySpan<byte> lowerName)
    {
        var p = from;
        while (p < html.Length)
        {
            var rel = html[p..].IndexOf("</"u8);
            if (rel < 0)
            {
                return -1;
            }

            var at = p + rel;
            if (MatchesName(html, at + CloseTagPrefixLength, lowerName))
            {
                return at;
            }

            p = at + CloseTagPrefixLength;
        }

        return -1;
    }

    /// <summary>Returns the offset just past the closing tag of a <c>script</c> or <c>style</c> element opened at <paramref name="lt"/>.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <param name="lt">Offset of the opening <c>&lt;</c>.</param>
    /// <returns>The resume offset; the end of the input when the element never closes.</returns>
    private static int SkipRawText(ReadOnlySpan<byte> html, int lt)
    {
        var name = MatchesName(html, lt + 1, ScriptName) ? ScriptName : StyleName;
        var close = FindClosingTag(html, lt + 1, name);
        return close < 0 ? html.Length : close + CloseTagPrefixLength;
    }

    /// <summary>Returns the offset just past the comment opened at <paramref name="lt"/>.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <param name="lt">Offset of the comment's <c>&lt;</c>.</param>
    /// <returns>The resume offset; the end of the input when the comment never closes.</returns>
    private static int SkipComment(ReadOnlySpan<byte> html, int lt)
    {
        var close = html[(lt + CommentOpenLength)..].IndexOf(CommentClose);
        return close < 0 ? html.Length : lt + CommentOpenLength + close + CommentClose.Length;
    }

    /// <summary>Rewrites the anchor opened at <paramref name="lt"/> when it is an external link that is not skipped.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <param name="lt">Offset of the anchor's <c>&lt;</c>.</param>
    /// <param name="options">Rewrite options.</param>
    /// <param name="siteHost">UTF-8 host of the site.</param>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="state">Scan progress; advanced past the anchor, and past its label point when one is written.</param>
    private static void TryRewriteAnchor(
        ReadOnlySpan<byte> html,
        int lt,
        ExternalLinksOptions options,
        ReadOnlySpan<byte> siteHost,
        IBufferWriter<byte> sink,
        ref ScanState state)
    {
        var attrsStart = lt + AnchorOpenLength;
        var tagEndRel = FindAnchorBoundary(html[attrsStart..]);
        if (tagEndRel < 0)
        {
            return;
        }

        var tagEnd = attrsStart + tagEndRel;
        state.Cursor = tagEnd + 1;
        var attrs = html[attrsStart..tagEnd];
        if (!IsProcessable(attrs, options, siteHost, out var opensNewTab))
        {
            return;
        }

        sink.Write(html[state.LastEmit..attrsStart]);
        WriteAttributes(attrs, options, opensNewTab, sink);
        sink.Write(html[tagEnd..(tagEnd + 1)]);
        state.LastEmit = tagEnd + 1;
        state.Changed = true;
        if (!opensNewTab || options.HiddenLabel is not [_, ..])
        {
            return;
        }

        var close = FindClosingTag(html, tagEnd + 1, AnchorName);
        if (close < 0)
        {
            return;
        }

        sink.Write(html[(tagEnd + 1)..close]);
        WriteLabel(options.HiddenLabel, sink);
        state.LastEmit = close;
        state.Cursor = close;
    }

    /// <summary>Finds the closing angle of an anchor opener without stopping inside an attribute value.</summary>
    /// <param name="tail">The input immediately after the anchor name.</param>
    /// <returns>The closing angle's relative offset, or -1 when the opener is incomplete.</returns>
    private static int FindAnchorBoundary(ReadOnlySpan<byte> tail)
    {
        var firstAngle = tail.IndexOf((byte)'>');
        if (firstAngle < 0)
        {
            return firstAngle;
        }

        // Typical rendered attributes use double quotes throughout. Mixed quotes can nest, so
        // their counts alone cannot tell whether the angle is inside an attribute.
        var prefix = tail[..firstAngle];
        return !prefix.Contains((byte)'\'') && (prefix.Count((byte)'"') & 1) == 0
            ? firstAngle
            : Utf8HtmlScanner.FindClosingAngle(tail);
    }

    /// <summary>Decides whether an anchor's attributes describe an external link this plugin should process.</summary>
    /// <param name="attrs">Tag body between <c>&lt;a</c> and <c>&gt;</c>.</param>
    /// <param name="options">Rewrite options.</param>
    /// <param name="siteHost">UTF-8 host of the site.</param>
    /// <param name="opensNewTab">Set to whether the processed link opens in a new tab.</param>
    /// <returns>True when the link is external, not skipped and not aimed at another target.</returns>
    private static bool IsProcessable(
        ReadOnlySpan<byte> attrs,
        ExternalLinksOptions options,
        ReadOnlySpan<byte> siteHost,
        out bool opensNewTab)
    {
        opensNewTab = false;
        var href = AnchorAttributeFinder.Find(attrs, HrefName);
        if (!href.Found
            || (href.Start > 0 && !AsciiByteHelpers.IsAsciiWhitespace(attrs[href.Start - 1]))
            || !ExternalLinkHost.TryGetHost(attrs[href.ValueStart..href.ValueEnd], out var host)
            || ExternalLinkHost.IsInternal(host, siteHost, options.InternalHosts))
        {
            return false;
        }

        var cls = AnchorAttributeFinder.Find(attrs, ClassName);
        if (cls.Found && HasAnyClass(attrs[cls.ValueStart..cls.ValueEnd], options.SkipClasses, ExternalLinksStylesheet.LinkClass))
        {
            return false;
        }

        var target = AnchorAttributeFinder.Find(attrs, TargetName);
        if (!target.Found)
        {
            opensNewTab = options.AddTarget;
            return true;
        }

        opensNewTab = AsciiByteHelpers.EqualsIgnoreAsciiCase(attrs[target.ValueStart..target.ValueEnd], BlankTarget);
        return opensNewTab;
    }

    /// <summary>Returns true when <paramref name="classValue"/> holds a skip class or the processed marker class.</summary>
    /// <param name="classValue">UTF-8 value of the <c>class</c> attribute.</param>
    /// <param name="skipClasses">Classes that exclude a link.</param>
    /// <param name="markerClass">Class that marks an already processed link.</param>
    /// <returns>True when a token matches.</returns>
    private static bool HasAnyClass(ReadOnlySpan<byte> classValue, byte[][] skipClasses, ReadOnlySpan<byte> markerClass)
    {
        var p = 0;
        while (p < classValue.Length)
        {
            p = AsciiByteHelpers.SkipWhitespace(classValue, p);
            var start = p;
            while (p < classValue.Length && !AsciiByteHelpers.IsAsciiWhitespace(classValue[p]))
            {
                p++;
            }

            if (p > start && IsListedClass(classValue[start..p], skipClasses, markerClass))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns true when <paramref name="className"/> is the marker class or one of the skip classes.</summary>
    /// <param name="className">One class name.</param>
    /// <param name="skipClasses">Classes that exclude a link.</param>
    /// <param name="markerClass">Class that marks an already processed link.</param>
    /// <returns>True on a match.</returns>
    private static bool IsListedClass(ReadOnlySpan<byte> className, byte[][] skipClasses, ReadOnlySpan<byte> markerClass)
    {
        if (className.SequenceEqual(markerClass))
        {
            return true;
        }

        for (var i = 0; i < skipClasses.Length; i++)
        {
            if (className.SequenceEqual(skipClasses[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Writes <paramref name="attrs"/> with the link class and merged <c>rel</c> applied, and a <c>target</c> when missing.</summary>
    /// <param name="attrs">Tag body between <c>&lt;a</c> and <c>&gt;</c>.</param>
    /// <param name="options">Rewrite options.</param>
    /// <param name="opensNewTab">Whether the link opens in a new tab.</param>
    /// <param name="sink">UTF-8 sink.</param>
    private static void WriteAttributes(
        ReadOnlySpan<byte> attrs,
        ExternalLinksOptions options,
        bool opensNewTab,
        IBufferWriter<byte> sink)
    {
        var cls = AnchorAttributeFinder.Find(attrs, ClassName);
        var rel = options.Rel is [_, ..] ? AnchorAttributeFinder.Find(attrs, RelName) : NamedAttribute.None;
        var written = 0;
        if (rel.Found && (!cls.Found || rel.Start < cls.Start))
        {
            WriteRel(attrs, rel, options.Rel, sink, ref written);
            WriteClass(attrs, cls, options.AddIcon, sink, ref written);
        }
        else
        {
            WriteClass(attrs, cls, options.AddIcon, sink, ref written);
            WriteRel(attrs, rel, options.Rel, sink, ref written);
        }

        sink.Write(attrs[written..]);
        if (!cls.Found)
        {
            sink.Write(" class=\""u8);
            sink.Write(ExternalLinksStylesheet.LinkClass);
            WriteIconClass(options.AddIcon, sink);
            sink.Write("\""u8);
        }

        if (options.Rel is [_, ..] && !rel.Found)
        {
            sink.Write(" rel=\""u8);
            XmlEntityEscaper.WriteEscaped(sink, options.Rel, XmlEntityEscaper.Mode.HtmlAttribute);
            sink.Write("\""u8);
        }

        var target = AnchorAttributeFinder.Find(attrs, TargetName);
        if (opensNewTab && !target.Found)
        {
            sink.Write(TargetBlankAttribute);
        }
    }

    /// <summary>Appends the link class to an existing <c>class</c> attribute.</summary>
    /// <param name="attrs">Tag body.</param>
    /// <param name="cls">The <c>class</c> attribute, or none.</param>
    /// <param name="addIcon">Whether to add the icon class too.</param>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="written">Offset in <paramref name="attrs"/> already written; advanced.</param>
    private static void WriteClass(
        ReadOnlySpan<byte> attrs,
        in NamedAttribute cls,
        bool addIcon,
        IBufferWriter<byte> sink,
        ref int written)
    {
        if (!cls.Found)
        {
            return;
        }

        sink.Write(attrs[written..cls.ValueEnd]);
        sink.Write(" "u8);
        sink.Write(ExternalLinksStylesheet.LinkClass);
        WriteIconClass(addIcon, sink);
        written = cls.ValueEnd;
    }

    /// <summary>Writes the icon class when <paramref name="addIcon"/> is set.</summary>
    /// <param name="addIcon">Whether the icon is wanted.</param>
    /// <param name="sink">UTF-8 sink.</param>
    private static void WriteIconClass(bool addIcon, IBufferWriter<byte> sink)
    {
        if (addIcon)
        {
            sink.Write(IconClassSuffix);
        }
    }

    /// <summary>Merges the configured <c>rel</c> tokens into an existing <c>rel</c> attribute.</summary>
    /// <param name="attrs">Tag body.</param>
    /// <param name="rel">The <c>rel</c> attribute, or none.</param>
    /// <param name="tokens">Tokens to merge in.</param>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="written">Offset in <paramref name="attrs"/> already written; advanced.</param>
    private static void WriteRel(
        ReadOnlySpan<byte> attrs,
        in NamedAttribute rel,
        byte[] tokens,
        IBufferWriter<byte> sink,
        ref int written)
    {
        if (!rel.Found)
        {
            return;
        }

        sink.Write(attrs[written..rel.ValueStart]);
        RelTokenMerger.MergeInto(attrs[rel.ValueStart..rel.ValueEnd], tokens, sink);
        written = rel.ValueEnd;
    }

    /// <summary>Writes the visually hidden label.</summary>
    /// <param name="label">UTF-8 label text.</param>
    /// <param name="sink">UTF-8 sink.</param>
    private static void WriteLabel(byte[] label, IBufferWriter<byte> sink)
    {
        sink.Write(LabelOpen);
        XmlEntityEscaper.WriteEscaped(sink, label, XmlEntityEscaper.Mode.Xml);
        sink.Write(LabelClose);
    }

    /// <summary>Mutable progress of one scan.</summary>
    private struct ScanState
    {
        /// <summary>Gets or sets the offset up to which the input has been written to the sink.</summary>
        public int LastEmit { get; set; }

        /// <summary>Gets or sets the offset the scan continues from.</summary>
        public int Cursor { get; set; }

        /// <summary>Gets or sets the number of open <c>pre</c> and <c>code</c> elements around the cursor.</summary>
        public int VerbatimDepth { get; set; }

        /// <summary>Gets or sets a value indicating whether any link has changed.</summary>
        public bool Changed { get; set; }
    }
}
