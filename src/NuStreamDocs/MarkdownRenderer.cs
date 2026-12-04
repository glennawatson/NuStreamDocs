// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Html;
using NuStreamDocs.Markdown;
using NuStreamDocs.Markdown.Common;
using NuStreamDocs.Yaml;

namespace NuStreamDocs;

/// <summary>Façade that runs <see cref="BlockScanner"/> followed by <see cref="HtmlEmitter"/>.</summary>
public static class MarkdownRenderer
{
    /// <summary>Initial capacity for the block buffer; sized for a typical page (~32 blocks) so the writer rarely re-grows.</summary>
    private const int InitialBlockCapacity = 32;

    /// <summary>Cap above which a parked block buffer is dropped instead of cached, so an outlier page doesn't pin a multi-MB array.</summary>
    private const int MaxCachedBlockCapacity = 4 * 1024;

    /// <summary>Cap above which a parked reference-rewrite buffer is dropped instead of cached, so an outlier page doesn't pin a multi-MB array.</summary>
    private const int MaxCachedRewriteCapacity = 256 * 1024;

    /// <summary>Per-thread parked reference-rewrite buffer reused across <see cref="Render"/> calls on the same worker.</summary>
    [ThreadStatic]
    private static ArrayBufferWriter<byte>? _rewriteBufferCache;

    /// <summary>Per-thread parked block buffer reused across <see cref="Render"/> calls on the same worker.</summary>
    [ThreadStatic]
    private static ArrayBufferWriter<BlockSpan>? _blockBufferCache;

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
        if (!TabExpander.MayNeedExpansion(markdown))
        {
            RenderBlocks(markdown, writer);
            return;
        }

        var expandedLength = TabExpander.MeasureExpanded(markdown);
        var expandedBuffer = ArrayPool<byte>.Shared.Rent(expandedLength);
        try
        {
            TabExpander.Expand(markdown, expandedBuffer);
            RenderBlocks(expandedBuffer.AsSpan(0, expandedLength), writer);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(expandedBuffer);
        }
    }

    /// <summary>Renders markdown that has no frontmatter and no indentation tabs.</summary>
    /// <param name="markdown">UTF-8 markdown source.</param>
    /// <param name="writer">UTF-8 sink for the rendered HTML.</param>
    private static void RenderBlocks(ReadOnlySpan<byte> markdown, IBufferWriter<byte> writer)
    {
        // CommonMark reference-style links: collect `[label]: url "title"` definitions and rewrite
        // every `[text][label]` / `[text][]` / collapsed `[label]` into the inline `[text](url)`
        // form before block scanning. Skips when the source has no `]:` sequence at all so the
        // common no-references hot path pays nothing beyond a vectorized IndexOf.
        ArrayBufferWriter<byte>? rewriteBuffer = null;
        if (LinkReferenceRewriter.MayContainReferences(markdown))
        {
            rewriteBuffer = _rewriteBufferCache;
            _rewriteBufferCache = null;
            if (rewriteBuffer is null)
            {
                rewriteBuffer = new(markdown.Length);
            }
            else
            {
                rewriteBuffer.ResetWrittenCount();
            }

            LinkReferenceRewriter.Rewrite(markdown, rewriteBuffer);
            markdown = rewriteBuffer.WrittenSpan;
        }

        var blockBuffer = _blockBufferCache;
        _blockBufferCache = null;
        if (blockBuffer is null)
        {
            blockBuffer = new(Math.Max(InitialBlockCapacity, BlockScanner.CountLines(markdown)));
        }
        else
        {
            blockBuffer.ResetWrittenCount();
        }

        try
        {
            _ = BlockScanner.Scan(markdown, blockBuffer);
            HtmlEmitter.Emit(markdown, blockBuffer.WrittenSpan, writer);
        }
        finally
        {
            if (blockBuffer.Capacity <= MaxCachedBlockCapacity)
            {
                _blockBufferCache = blockBuffer;
            }

            if (rewriteBuffer is { Capacity: <= MaxCachedRewriteCapacity })
            {
                _rewriteBufferCache = rewriteBuffer;
            }
        }
    }
}
