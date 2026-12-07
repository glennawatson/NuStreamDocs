// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Html;
using NuStreamDocs.Markdown;
using NuStreamDocs.Markdown.Common;
using NuStreamDocs.Yaml;

namespace NuStreamDocs;

/// <summary>Façade that runs <see cref="BlockScanner"/> followed by <see cref="HtmlEmitter"/>.</summary>
public static class MarkdownRenderer
{
    /// <summary>Maximum number of descriptors kept on the stack for one render.</summary>
    private const int StackBlockCapacity = 256;

    /// <summary>Maximum expanded source bytes held on the stack for one render.</summary>
    private const int StackExpansionCapacity = 4096;

    /// <summary>Cap above which a parked block buffer is dropped instead of cached, so an outlier page doesn't pin a multi-MB array.</summary>
    private const int MaxCachedBlockCapacity = 4 * 1024;

    /// <summary>Per-thread parked block buffer reused across <see cref="Render"/> calls on the same worker.</summary>
    [ThreadStatic]
    private static BlockSpan[]? _blockBufferCache;

    /// <summary>Renders <paramref name="markdown"/> as UTF-8 HTML into <paramref name="writer"/>.</summary>
    /// <param name="markdown">UTF-8 markdown source.</param>
    /// <param name="writer">UTF-8 sink for the rendered HTML.</param>
    public static void Render(ReadOnlySpan<byte> markdown, IBufferWriter<byte> writer)
    {
        // Skip past any leading YAML frontmatter so the `---` opener and
        // its key-value lines don't render as a thematic break + paragraphs.
        // Frontmatter is contract-level metadata for the build pipeline; it
        // should never reach the block scanner.
        if (YamlByteScanner.TryFindFrontmatter(markdown, out _, out var bodyStart))
        {
            markdown = markdown[bodyStart..];
        }

        // Tabs in line indentation become spaces so nested lists and code blocks see stable columns.
        // The vectorized IndexOf keeps the tab-free common case free of any copy.
        var firstTab = markdown.IndexOf((byte)'\t');
        if (firstTab < 0)
        {
            RenderBlocks(markdown, writer);
            return;
        }

        RenderWithTabs(markdown, firstTab, writer);
    }

    /// <summary>Discards the block storage parked on the current thread.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ClearBlockBuffer() => _blockBufferCache = null;

    /// <summary>Expands indentation tabs only when they change the source.</summary>
    /// <param name="markdown">UTF-8 markdown source.</param>
    /// <param name="firstTab">Offset of the first tab in the source.</param>
    /// <param name="writer">UTF-8 sink for the rendered HTML.</param>
    private static void RenderWithTabs(ReadOnlySpan<byte> markdown, int firstTab, IBufferWriter<byte> writer)
    {
        var expandedLength = TabExpander.MeasureExpanded(markdown, firstTab, out var needsExpansion);
        if (!needsExpansion)
        {
            RenderBlocks(markdown, writer);
            return;
        }

        byte[]? rented = null;
        Span<byte> expanded = expandedLength <= StackExpansionCapacity
            ? stackalloc byte[expandedLength]
            : (rented = ArrayPool<byte>.Shared.Rent(expandedLength)).AsSpan(0, expandedLength);
        try
        {
            TabExpander.Expand(markdown, firstTab, expanded);
            RenderBlocks(expanded, writer);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <summary>Renders markdown that has no frontmatter and no indentation tabs.</summary>
    /// <param name="markdown">UTF-8 markdown source.</param>
    /// <param name="writer">UTF-8 sink for the rendered HTML.</param>
    private static void RenderBlocks(ReadOnlySpan<byte> markdown, IBufferWriter<byte> writer)
    {
        PageBuilderRental rewriteBuffer = default;
        BlockSpan[]? blockBuffer = null;
        try
        {
            // Block descriptors point into whichever Markdown buffer reaches the scanner.
            if (LinkReferenceRewriter.TryRewriteToRental(markdown, ref rewriteBuffer))
            {
                markdown = rewriteBuffer.Writer.WrittenSpan;
            }

            var lineCount = BlockScanner.CountLines(markdown);
            Span<BlockSpan> blocks = lineCount <= StackBlockCapacity
                ? stackalloc BlockSpan[lineCount]
                : (blockBuffer = RentBlockBuffer(lineCount)).AsSpan(0, lineCount);
            BlockScanner.ScanInto(markdown, blocks);
            HtmlEmitter.Emit(markdown, blocks, writer);
        }
        finally
        {
            if (blockBuffer is { Length: <= MaxCachedBlockCapacity })
            {
                _blockBufferCache = blockBuffer;
            }

            rewriteBuffer.Dispose();
        }
    }

    /// <summary>Takes the cached block array if it can hold the entire document.</summary>
    /// <param name="length">Number of lines in the document.</param>
    /// <returns>Storage large enough for the block descriptors.</returns>
    private static BlockSpan[] RentBlockBuffer(int length)
    {
        if (_blockBufferCache is not { } cached || cached.Length < length)
        {
            return new BlockSpan[length];
        }

        ClearBlockBuffer();
        return cached;
    }
}
