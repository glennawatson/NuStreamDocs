// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections.Concurrent;
using NuStreamDocs.Common;
using NuStreamDocs.Privacy.Bytes;

namespace NuStreamDocs.Privacy;

/// <summary>Runs every privacy byte scanner (mixed-content, anchor hardening, URL rewrite) against the page HTML.</summary>
internal static class PrivacyRewriter
{
    /// <summary>Runs every privacy rewrite pass against <paramref name="html"/>, writing the result directly into <paramref name="sink"/>.</summary>
    /// <param name="html">Page HTML.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="registry">URL registry.</param>
    /// <param name="filter">Host filter.</param>
    /// <param name="sink">Destination buffer; only written to when at least one pass changed the input.</param>
    /// <param name="csp">Optional destination for CSP hashes of the emitted style and script bodies.</param>
    /// <returns>True when bytes were written to <paramref name="sink"/>; false when no pass changed the input.</returns>
    internal static bool TryRewriteInto(
        ReadOnlySpan<byte> html,
        in PrivacyOptions options,
        ExternalAssetRegistry registry,
        HostFilter filter,
        IBufferWriter<byte> sink,
        (ConcurrentDictionary<byte[], byte> Styles, ConcurrentDictionary<byte[], byte> Scripts)? csp)
    {
        using var rentalA = PageBuilderPool.Rent(html.Length);
        using var rentalB = PageBuilderPool.Rent(html.Length);
        StageBuffers slots = new(rentalA.Writer, rentalB.Writer);

        ReadOnlyMemory<byte> current = default;
        var changed = false;

        if (options.UpgradeMixedContent)
        {
            TryRunMixedContent(html, ref current, ref slots, ref changed);
        }

        if (options.AddRelNoOpener || options.AddTargetBlank)
        {
            TryRunAnchor(html, options, ref current, ref slots, ref changed);
        }

        UrlRewriteContext ctx = new(filter, registry);
        TryRunUrlPass(html, ctx, ref current, ref slots, ref changed);

        if (!changed)
        {
            return false;
        }

        if (csp is { } hashes)
        {
            CspHashCollector.Collect(current.Span, hashes.Styles, hashes.Scripts);
        }

        sink.Write(current.Span);
        return true;
    }

    /// <summary>Runs the mixed-content upgrade stage and rotates the buffers when it rewrites.</summary>
    /// <param name="originalHtml">Original UTF-8 source (used as the input on the first stage that runs).</param>
    /// <param name="current">Current pipeline output; updated when this stage rewrites.</param>
    /// <param name="slots">Two-buffer rotation slots.</param>
    /// <param name="changed">Tracks whether any stage has rewritten so far.</param>
    private static void TryRunMixedContent(
        ReadOnlySpan<byte> originalHtml,
        ref ReadOnlyMemory<byte> current,
        ref StageBuffers slots,
        ref bool changed)
    {
        slots.Spare.ResetWrittenCount();
        if (!MixedContentBytes.RewriteInto(originalHtml, slots.Spare))
        {
            return;
        }

        current = slots.Spare.WrittenMemory;
        slots = slots.Swap();
        changed = true;
    }

    /// <summary>Runs the anchor-hardening stage and rotates the buffers when it rewrites.</summary>
    /// <param name="originalHtml">Original UTF-8 source.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="current">Current pipeline output; updated when this stage rewrites.</param>
    /// <param name="slots">Two-buffer rotation slots.</param>
    /// <param name="changed">Tracks whether any stage has rewritten so far.</param>
    private static void TryRunAnchor(
        ReadOnlySpan<byte> originalHtml,
        in PrivacyOptions options,
        ref ReadOnlyMemory<byte> current,
        ref StageBuffers slots,
        ref bool changed)
    {
        slots.Spare.ResetWrittenCount();
        if (!AnchorBytes.RewriteInto(changed ? current.Span : originalHtml, options.AddRelNoOpener, options.AddTargetBlank, slots.Spare))
        {
            return;
        }

        current = slots.Spare.WrittenMemory;
        slots = slots.Swap();
        changed = true;
    }

    /// <summary>Runs the combined URL pass (asset attributes + srcset + inline-style url() in one walk) and rotates the buffers when it rewrites.</summary>
    /// <param name="originalHtml">Original UTF-8 source.</param>
    /// <param name="ctx">URL-rewrite context.</param>
    /// <param name="current">Current pipeline output; updated when this stage rewrites.</param>
    /// <param name="slots">Two-buffer rotation slots.</param>
    /// <param name="changed">Tracks whether any stage has rewritten so far.</param>
    private static void TryRunUrlPass(
        ReadOnlySpan<byte> originalHtml,
        in UrlRewriteContext ctx,
        ref ReadOnlyMemory<byte> current,
        ref StageBuffers slots,
        ref bool changed)
    {
        slots.Spare.ResetWrittenCount();
        if (!ExternalUrlScanner.RewriteInto(changed ? current.Span : originalHtml, ctx, slots.Spare))
        {
            return;
        }

        current = slots.Spare.WrittenMemory;
        slots = slots.Swap();
        changed = true;
    }

    /// <summary>Two-buffer rotation pair — <see cref="Spare"/> is the next stage's target; <see cref="Other"/> holds the prior output (or is empty before any stage has rewritten).</summary>
    /// <param name="Spare">Buffer the next stage writes into.</param>
    /// <param name="Other">Buffer holding the prior stage's output.</param>
    private readonly record struct StageBuffers(ArrayBufferWriter<byte> Spare, ArrayBufferWriter<byte> Other)
    {
        /// <summary>Swaps the two buffers; called after a stage commits to a rewrite so the next stage writes into the freed buffer.</summary>
        /// <returns>The swapped pair.</returns>
        public StageBuffers Swap() => new(Spare: Other, Other: Spare);
    }
}
