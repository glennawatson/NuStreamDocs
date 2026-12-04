// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;

namespace NuStreamDocs.Toc;

/// <summary>
/// Renders a <see cref="Heading"/> array into a nested <c>&lt;nav&gt;</c>/<c>&lt;ul&gt;</c>
/// fragment matching mkdocs-material's per-page TOC shape. Headings outside
/// <see cref="TocOptions.MinLevel"/>/<see cref="TocOptions.MaxLevel"/> are skipped.
/// </summary>
internal static class TocFragmentRenderer
{
    /// <summary>Maximum number of nested items for HTML headings h1 through h6.</summary>
    private const int MaxNestingDepth = 6;

    /// <summary>Receives the same emitted fragments for sizing and writing.</summary>
    private interface IFragmentSink
    {
        /// <summary>Consumes the next fragment.</summary>
        /// <param name="bytes">Fragment bytes.</param>
        void Write(ReadOnlySpan<byte> bytes);
    }

    /// <summary>Gets the UTF-8 entity for the <c>&amp;gt;</c> replacement.</summary>
    private static ReadOnlySpan<byte> EntityGt => "&gt;"u8;

    /// <summary>Gets the UTF-8 entity for the <c>&amp;amp;</c> replacement.</summary>
    private static ReadOnlySpan<byte> EntityAmp => "&amp;"u8;

    /// <summary>Gets the UTF-8 entity for the <c>&amp;quot;</c> replacement.</summary>
    private static ReadOnlySpan<byte> EntityQuot => "&quot;"u8;

    /// <summary>Gets the opening of the wrapper nav element.</summary>
    private static ReadOnlySpan<byte> NavOpen =>
        "<nav class=\"md-nav md-nav--secondary\" aria-label=\"On this page\"><ul class=\"md-nav__list\">"u8;

    /// <summary>Gets the close of the wrapper nav element.</summary>
    private static ReadOnlySpan<byte> NavClose => "</ul></nav>"u8;

    /// <summary>Gets the list-item open tag.</summary>
    private static ReadOnlySpan<byte> LiOpen => "<li class=\"md-nav__item\">"u8;

    /// <summary>Gets the list-item close tag.</summary>
    private static ReadOnlySpan<byte> LiClose => "</li>"u8;

    /// <summary>Gets the ul open tag for nested children.</summary>
    private static ReadOnlySpan<byte> UlOpen => "<ul class=\"md-nav__list\">"u8;

    /// <summary>Gets the ul close tag.</summary>
    private static ReadOnlySpan<byte> UlClose => "</ul>"u8;

    /// <summary>Gets the anchor-open prefix including class and href.</summary>
    private static ReadOnlySpan<byte> AnchorOpenStart => "<a class=\"md-nav__link\" href=\"#"u8;

    /// <summary>Gets the anchor-open mid-section between href and title text.</summary>
    private static ReadOnlySpan<byte> AnchorOpenEnd => "\">"u8;

    /// <summary>Gets the anchor close tag.</summary>
    private static ReadOnlySpan<byte> AnchorClose => "</a>"u8;

    /// <summary>Renders <paramref name="headings"/> into <paramref name="writer"/>.</summary>
    /// <param name="snapshot">Original HTML snapshot — used to read heading inner text.</param>
    /// <param name="headings">Headings (already slug-assigned).</param>
    /// <param name="options">Plugin options (filters by min/max level).</param>
    /// <param name="writer">Output sink.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Render(
        ReadOnlySpan<byte> snapshot,
        Heading[] headings,
        in TocOptions options,
        IBufferWriter<byte> writer) =>
        RenderBetween(snapshot, headings, in options, [], [], writer);

    /// <summary>Renders the TOC between the parts of the page on either side of its marker.</summary>
    /// <param name="snapshot">Original HTML used to read heading titles.</param>
    /// <param name="headings">Headings with assigned slugs.</param>
    /// <param name="options">Heading level filter.</param>
    /// <param name="prefix">Page bytes before the fragment.</param>
    /// <param name="suffix">Page bytes after the fragment.</param>
    /// <param name="writer">Output sink.</param>
    internal static void RenderBetween(
        ReadOnlySpan<byte> snapshot,
        ReadOnlySpan<Heading> headings,
        in TocOptions options,
        ReadOnlySpan<byte> prefix,
        ReadOnlySpan<byte> suffix,
        IBufferWriter<byte> writer)
    {
        var capacity = EstimateCapacity(headings, in options);
        var buffer = writer as ArrayBufferWriter<byte>;
        if (buffer is not null)
        {
            var bodyBytes = checked(prefix.Length + suffix.Length);
            var reservation = checked(bodyBytes + capacity);
            if (reservation > buffer.FreeCapacity)
            {
                // Count the fragment only when the estimate would grow the writer.
                // Stripped tags can make an apparently too-small buffer fit.
                SizeSink counter = default;
                if (capacity is not 0)
                {
                    RenderFragment(snapshot, headings, in options, ref counter);
                }

                Utf8StringWriter.ReserveContiguousAppend(buffer, checked(bodyBytes + counter.Length));
            }
        }

        Utf8StringWriter.Write(writer, prefix);
        if (capacity is not 0)
        {
            if (buffer is null)
            {
                _ = writer.GetSpan(capacity);
            }

            var sink = new WriterSink(writer);
            RenderFragment(snapshot, headings, in options, ref sink);
        }

        Utf8StringWriter.Write(writer, suffix);
    }

    /// <summary>Writes the navigation fragment for a page with at least one included heading.</summary>
    /// <typeparam name="TSink">Type of sink that receives the fragment bytes.</typeparam>
    /// <param name="snapshot">Original HTML used to read heading titles.</param>
    /// <param name="headings">Headings with assigned slugs.</param>
    /// <param name="options">Heading level filter.</param>
    /// <param name="sink">Fragment sink.</param>
    private static void RenderFragment<TSink>(
        ReadOnlySpan<byte> snapshot,
        ReadOnlySpan<Heading> headings,
        in TocOptions options,
        ref TSink sink)
        where TSink : struct, IFragmentSink
    {
        sink.Write(NavOpen);

        // Stack tracks the levels of currently-open <li> items (parent chain).
        // Invariants:
        //   - For each entry on the stack we have written <li><a>...</a> but not yet </li>.
        //   - Between consecutive same-level siblings we close </li> then open <li>.
        //   - When level deepens we open <ul> inside the still-open parent <li>.
        //   - When level shallows we close </li></ul> for each level dropped.
        Span<int> levels = stackalloc int[MaxNestingDepth];
        var depth = 0;
        for (var i = 0; i < headings.Length; i++)
        {
            ref readonly var heading = ref headings[i];
            if (heading.Level < options.MinLevel || heading.Level > options.MaxLevel)
            {
                continue;
            }

            EmitHeading(snapshot, in heading, levels, ref depth, ref sink);
        }

        sink.Write(LiClose);
        for (var i = 1; i < depth; i++)
        {
            sink.Write(UlClose);
            sink.Write(LiClose);
        }

        sink.Write(NavClose);
    }

    /// <summary>Closes/opens nesting around <paramref name="heading"/> and emits its list item.</summary>
    /// <typeparam name="TSink">Type of sink that receives the fragment bytes.</typeparam>
    /// <param name="snapshot">Original HTML.</param>
    /// <param name="heading">Heading to emit.</param>
    /// <param name="levels">Stack of currently-open heading levels.</param>
    /// <param name="depth">Number of open items, updated as items are closed or opened.</param>
    /// <param name="sink">Fragment sink.</param>
    private static void EmitHeading<TSink>(
        ReadOnlySpan<byte> snapshot,
        in Heading heading,
        Span<int> levels,
        ref int depth,
        ref TSink sink)
        where TSink : struct, IFragmentSink
    {
        // Close any siblings/deeper that should not contain this heading.
        // Track whether we popped a same-level sibling: when we did, the parent's
        // child <ul> is still open and we must not emit another UlOpen below.
        var poppedSibling = false;
        while (depth > 0 && levels[depth - 1] >= heading.Level)
        {
            depth--;
            var top = levels[depth];
            sink.Write(LiClose);

            if (top == heading.Level)
            {
                poppedSibling = true;
            }

            // Only close a nested <ul> when we're leaving a level that
            // was actually nested under another <li>. The outer <ul>
            // is owned by NavOpen / NavClose.
            if (top > heading.Level && depth > 0)
            {
                sink.Write(UlClose);
            }
        }

        // If we're deeper than the current parent, open a child <ul> inside its <li>.
        // Skip when we just popped a sibling — the surrounding <ul> is still open.
        if (!poppedSibling && depth > 0)
        {
            sink.Write(UlOpen);
        }

        EmitItem(snapshot, in heading, ref sink);
        levels[depth] = heading.Level;
        depth++;
    }

    /// <summary>Emits a single <c>&lt;li&gt;&lt;a/&gt;</c> for <paramref name="heading"/>.</summary>
    /// <typeparam name="TSink">Type of sink that receives the fragment bytes.</typeparam>
    /// <param name="snapshot">Original HTML.</param>
    /// <param name="heading">Heading record.</param>
    /// <param name="sink">Fragment sink.</param>
    private static void EmitItem<TSink>(ReadOnlySpan<byte> snapshot, in Heading heading, ref TSink sink)
        where TSink : struct, IFragmentSink
    {
        sink.Write(LiOpen);
        sink.Write(AnchorOpenStart);
        sink.Write(heading.Slug);
        sink.Write(AnchorOpenEnd);
        WriteEscapedTitle(ref sink, snapshot[heading.TextStart..heading.TextEnd]);
        sink.Write(AnchorClose);
    }

    /// <summary>Emits the heading inner text, stripping tags and escaping HTML-special bytes.</summary>
    /// <typeparam name="TSink">Type of sink that receives the fragment bytes.</typeparam>
    /// <param name="sink">Fragment sink.</param>
    /// <param name="inner">Bytes between the heading open and close tags.</param>
    private static void WriteEscapedTitle<TSink>(ref TSink sink, ReadOnlySpan<byte> inner)
        where TSink : struct, IFragmentSink
    {
        var i = 0;
        var runStart = 0;
        while (i < inner.Length)
        {
            var b = inner[i];

            // Nested tag — flush text-so-far, then skip past the close angle.
            if (b is (byte)'<')
            {
                FlushEscaped(ref sink, inner[runStart..i]);
                var tagTail = i + 1;
                var closeRel = Utf8HtmlScanner.FindTagEnd(inner[tagTail..]);
                if (closeRel < 0)
                {
                    runStart = inner.Length;
                    break;
                }

                i = tagTail + closeRel + 1;
                runStart = i;
                continue;
            }

            i++;
        }

        if (runStart >= inner.Length)
        {
            return;
        }

        FlushEscaped(ref sink, inner[runStart..]);
    }

    /// <summary>Emits a run of text with HTML-special bytes replaced by entities.</summary>
    /// <typeparam name="TSink">Type of sink that receives the fragment bytes.</typeparam>
    /// <param name="sink">Fragment sink.</param>
    /// <param name="text">A run of UTF-8 bytes containing no <c>&lt;</c>.</param>
    private static void FlushEscaped<TSink>(ref TSink sink, ReadOnlySpan<byte> text)
        where TSink : struct, IFragmentSink
    {
        var runStart = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var entity = EntityFor(text[i]);
            if (entity.IsEmpty)
            {
                continue;
            }

            if (i > runStart)
            {
                sink.Write(text[runStart..i]);
            }

            sink.Write(entity);
            runStart = i + 1;
        }

        if (runStart >= text.Length)
        {
            return;
        }

        sink.Write(text[runStart..]);
    }

    /// <summary>Returns the entity span for a special byte; an empty span when the byte is plain.</summary>
    /// <param name="b">Candidate byte.</param>
    /// <returns>Entity bytes or empty.</returns>
    private static ReadOnlySpan<byte> EntityFor(byte b) => b switch
    {
        (byte)'>' => EntityGt,
        (byte)'&' => EntityAmp,
        (byte)'"' => EntityQuot,
        _ => default
    };

    /// <summary>Estimates the space needed for the included headings before escaping titles.</summary>
    /// <param name="headings">Source list.</param>
    /// <param name="options">Heading level filter.</param>
    /// <returns>Suggested writer capacity, or zero if no headings pass the filter.</returns>
    private static int EstimateCapacity(ReadOnlySpan<Heading> headings, in TocOptions options)
    {
        var itemOverhead = LiOpen.Length + LiClose.Length + AnchorOpenStart.Length + AnchorOpenEnd.Length + AnchorClose.Length;
        var listOverhead = UlOpen.Length + UlClose.Length;
        var capacity = 0;
        var previousLevel = 0;
        for (var i = 0; i < headings.Length; i++)
        {
            ref readonly var heading = ref headings[i];
            if (heading.Level < options.MinLevel || heading.Level > options.MaxLevel)
            {
                continue;
            }

            capacity += itemOverhead + heading.Slug.AsSpan().Length + (heading.TextEnd - heading.TextStart);
            if (previousLevel is not 0 && previousLevel != heading.Level)
            {
                capacity += listOverhead;
            }

            previousLevel = heading.Level;
        }

        return capacity is 0 ? 0 : capacity + NavOpen.Length + NavClose.Length;
    }

    /// <summary>Counts the bytes that the navigation fragment requires.</summary>
    private struct SizeSink : IFragmentSink
    {
        /// <summary>Gets the number of bytes seen.</summary>
        public int Length { get; private set; }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write(ReadOnlySpan<byte> bytes) => Length = checked(Length + bytes.Length);
    }

    /// <summary>Writes the fragments to the caller's sink.</summary>
    /// <param name="writer">Destination for navigation HTML.</param>
    private readonly struct WriterSink(IBufferWriter<byte> writer) : IFragmentSink
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write(ReadOnlySpan<byte> bytes) => Utf8StringWriter.Write(writer, bytes);
    }
}
