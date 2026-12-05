// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.LinkValidator;

/// <summary>
/// Walks every page's <see cref="PageLinks.InternalAssets"/> entries (image <c>src</c>, asset
/// <c>href</c>) and reports references whose target file isn't on disk under the site output —
/// the shape that produces broken &lt;img&gt; / &lt;link&gt; / asset-download &lt;a&gt; tags.
/// </summary>
public static class AssetReferenceValidator
{
    /// <summary>Runs the validator and returns the full diagnostic set.</summary>
    /// <param name="corpus">The pre-built corpus.</param>
    /// <param name="parallelism">Maximum parallel page checks.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Diagnostics in arbitrary order.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Task<LinkDiagnostic[]> ValidateAsync(
        ValidationCorpus corpus,
        int parallelism,
        CancellationToken cancellationToken) =>
        LinkValidationRun.HasNoLinks(corpus, assets: true, parallelism, cancellationToken)
            ? LinkValidationRun.EmptyResult
            : LinkValidationRun.ForEachPageAsync(corpus, parallelism, ValidatePage, cancellationToken);

    /// <summary>Walks one page's asset references and reports any miss.</summary>
    /// <param name="corpus">Corpus.</param>
    /// <param name="page">Page being validated.</param>
    /// <param name="sink">Diagnostic accumulator.</param>
    private static void ValidatePage(ValidationCorpus corpus, PageLinks page, ConcurrentBag<LinkDiagnostic> sink)
    {
        if (page.InternalAssets.Length is 0)
        {
            return;
        }

        PageContext context = new(corpus, page, sink);
        try
        {
            for (var i = 0; i < page.InternalAssets.Length; i++)
            {
                context.ResolveAndReport(page.InternalAssets[i]);
            }
        }
        finally
        {
            context.Dispose();
        }
    }

    /// <summary>Resolves and reports asset references on one page.</summary>
    /// <param name="site">Validation site.</param>
    /// <param name="source">Source page being validated.</param>
    /// <param name="sink">Diagnostic accumulator.</param>
    private ref struct PageContext(
        ValidationCorpus site,
        PageLinks source,
        ConcurrentBag<LinkDiagnostic> sink)
    {
        /// <summary>Initial pooled-buffer capacity for the diagnostic-message byte-pipe; covers the per-page miss without growth.</summary>
        private const int InitialMessageCapacity = 192;

        /// <summary>Initial capacity for normalized asset paths, in bytes.</summary>
        private const int ScratchBufferSize = 1024;

        /// <summary>Hash byte separating an asset URL from any trailing fragment.</summary>
        private const byte HashByte = (byte)'#';

        /// <summary>Question-mark byte separating an asset URL from any trailing query.</summary>
        private const byte QueryByte = (byte)'?';

        /// <summary>Forward-slash byte used everywhere as the path separator.</summary>
        private const byte SlashByte = (byte)'/';

        /// <summary>Length of the common directory prefix for this page's relative URLs.</summary>
        private readonly int _sourceDirectoryLength = LastSlashIndex(source.PageUrl);

        /// <summary>Resolved asset paths already reported on this page.</summary>
        private ReportedLinkTargets _reported = new(source.InternalAssets.Length);

        /// <summary>Reusable destination for the normalized URL.</summary>
        private byte[] _scratch = ArrayPool<byte>.Shared.Rent(ScratchBufferSize);

        /// <summary>Releases the page's diagnostic tracking storage.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose()
        {
            _reported.Return();
            ArrayPool<byte>.Shared.Return(_scratch);
        }

        /// <summary>Resolves one asset reference against the corpus and reports any miss.</summary>
        /// <param name="rawAsset">Raw asset bytes from the page (with optional <c>#</c> / <c>?</c> tail).</param>
        public void ResolveAndReport(byte[] rawAsset)
        {
            var span = rawAsset.AsSpan();
            if (span.IsEmpty)
            {
                return;
            }

            var pathSpan = StripTail(span);
            if (pathSpan.IsEmpty)
            {
                return;
            }

            var directoryLength = pathSpan[0] == SlashByte ? 0 : _sourceDirectoryLength;
            var capacity = checked(directoryLength + 1 + pathSpan.Length);
            if (capacity > _scratch.Length)
            {
                var replacement = ArrayPool<byte>.Shared.Rent(capacity);
                ArrayPool<byte>.Shared.Return(_scratch);
                _scratch = replacement;
            }

            var normalized = _scratch.AsSpan();
            var prefix = Normalize(source.PageUrl.AsSpan(0, directoryLength), normalized, 0);
            var written = Normalize(pathSpan, normalized, prefix);
            var lastSegment = pathSpan[(pathSpan.LastIndexOf(SlashByte) + 1)..];
            if (written > 0 && lastSegment is [] or [(byte)'.'] or [(byte)'.', (byte)'.'])
            {
                normalized[written] = SlashByte;
                written++;
            }

            var resolved = normalized[..written];
            if (site.ContainsAsset(resolved))
            {
                return;
            }

            ReportOnce(rawAsset, resolved);
        }

        /// <summary>Drops <c>#fragment</c> / <c>?query</c> tail from <paramref name="span"/>.</summary>
        /// <param name="span">Raw asset bytes.</param>
        /// <returns>The path-only slice.</returns>
        private static ReadOnlySpan<byte> StripTail(ReadOnlySpan<byte> span)
        {
            var cut = span.IndexOfAny(HashByte, QueryByte);
            return cut < 0 ? span : span[..cut];
        }

        /// <summary>Returns the offset of the last <c>/</c> in <paramref name="span"/>, or 0 when absent.</summary>
        /// <param name="span">Forward-slashed path bytes.</param>
        /// <returns>Offset of the last separator; 0 for root-level paths.</returns>
        private static int LastSlashIndex(ReadOnlySpan<byte> span)
        {
            var i = span.LastIndexOf(SlashByte);
            return i < 0 ? 0 : i;
        }

        /// <summary>Normalizes <c>..</c> / <c>.</c> path segments into <paramref name="destination"/>.</summary>
        /// <param name="source">Combined path bytes.</param>
        /// <param name="destination">Pre-sized output span.</param>
        /// <param name="written">Length of the normalized prefix already in the destination.</param>
        /// <returns>Number of bytes written.</returns>
        private static int Normalize(ReadOnlySpan<byte> source, in Span<byte> destination, int written)
        {
            foreach (var range in source.Split(SlashByte))
            {
                written = ApplySegment(source[range], destination, written);
            }

            return written;
        }

        /// <summary>Applies one path segment to the normalized output buffer.</summary>
        /// <param name="segment">The segment bytes between separators.</param>
        /// <param name="destination">Output buffer.</param>
        /// <param name="written">Bytes written so far.</param>
        /// <returns>New write position.</returns>
        private static int ApplySegment(ReadOnlySpan<byte> segment, in Span<byte> destination, int written)
        {
            switch (segment)
            {
                case [(byte)'.', (byte)'.']:
                    return Math.Max(0, destination[..written].LastIndexOf(SlashByte));
                case [(byte)'.'] or []:
                    return written;
            }

            if (written > 0)
            {
                destination[written] = SlashByte;
                written++;
            }

            segment.CopyTo(destination[written..]);
            return written + segment.Length;
        }

        /// <summary>Builds the missing-asset diagnostic at the byte → ApiCompatString boundary.</summary>
        /// <param name="sourcePageBytes">Source page URL bytes.</param>
        /// <param name="rawAsset">Original raw asset bytes (for the diagnostic record).</param>
        /// <param name="resolved">Resolved asset path bytes (no fragment / query).</param>
        /// <returns>The diagnostic record.</returns>
        private static LinkDiagnostic BuildDiagnostic(
            byte[] sourcePageBytes,
            byte[] rawAsset,
            ReadOnlySpan<byte> resolved)
        {
            using var rental = PageBuilderPool.Rent(InitialMessageCapacity);
            var writer = rental.Writer;
            writer.Write("Local asset target '"u8);
            writer.Write(resolved);
            writer.Write("' is not on disk under the site output."u8);
            return new(
                Encoding.UTF8.GetString(sourcePageBytes),
                Encoding.UTF8.GetString(rawAsset),
                LinkSeverity.Error,
                Encoding.UTF8.GetString(writer.WrittenSpan));
        }

        /// <summary>Adds a diagnostic only when <paramref name="resolved"/> hasn't already been reported on this page.</summary>
        /// <param name="rawAsset">Original raw asset bytes.</param>
        /// <param name="resolved">Resolved asset path bytes.</param>
        private void ReportOnce(byte[] rawAsset, ReadOnlySpan<byte> resolved)
        {
            if (!_reported.Add(resolved))
            {
                return;
            }

            sink.Add(BuildDiagnostic(source.PageUrl, rawAsset, resolved));
        }
    }
}
