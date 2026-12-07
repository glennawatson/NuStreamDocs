// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Autorefs.Logging;
using NuStreamDocs.Common;

namespace NuStreamDocs.Autorefs;

/// <summary>Rewrites <c>@autoref:ID</c> markers in emitted HTML to URLs resolved from an <see cref="AutorefsRegistry"/>; unresolved markers fall back to <c>#</c>.</summary>
public static class AutorefsRewriter
{
    /// <summary>Rewrites every <c>.html</c> file beneath <paramref name="outputRoot"/> in place.</summary>
    /// <param name="outputRoot">Absolute path to the site output root.</param>
    /// <param name="registry">Registry to resolve against.</param>
    /// <returns>Number of files rewritten.</returns>
    public static int RewriteAll(in DirectoryPath outputRoot, AutorefsRegistry registry)
    {
        ArgumentException.ThrowIfNullOrEmpty(outputRoot.Value);

        if (!outputRoot.Exists() || registry.Count is 0)
        {
            return 0;
        }

        // Materialize the file list once so the parallel pass partitions a stable input.
        var files = Directory.GetFiles(outputRoot.Value, "*.html", SearchOption.AllDirectories);
        var rewritten = 0;

        // Capture-by-ref via local action; Parallel.ForEach passes the file path through as the body input.
        var registryLocal = registry;
        _ = Parallel.ForEach(files, file => Interlocked.Add(ref rewritten, RewriteOne(file, registryLocal) ? 1 : 0));
        return rewritten;
    }

    /// <summary>Rewrites every <c>.html</c> file beneath <paramref name="outputRoot"/> emitting per-reference log events.</summary>
    /// <param name="outputRoot">Absolute path to the site output root.</param>
    /// <param name="registry">Registry to resolve against.</param>
    /// <param name="logger">Logger that receives per-reference debug/warning events.</param>
    /// <returns>Counts of resolved and missing references across the site.</returns>
    public static (int Resolved, int Missing) RewriteAll(
        in DirectoryPath outputRoot,
        AutorefsRegistry registry,
        ILogger logger)
    {
        ArgumentException.ThrowIfNullOrEmpty(outputRoot.Value);

        if (!outputRoot.Exists() || registry.Count is 0)
        {
            return (0, 0);
        }

        var files = Directory.GetFiles(outputRoot.Value, "*.html", SearchOption.AllDirectories);
        var resolved = 0;
        var missing = 0;
        var registryLocal = registry;
        var loggerLocal = logger;

        _ = Parallel.ForEach(files, file =>
        {
            RewriteTotals local = default;
            RewriteOneLogged(file, registryLocal, loggerLocal, ref local);
            _ = Interlocked.Add(ref resolved, local.Resolved);
            _ = Interlocked.Add(ref missing, local.Missing);
        });

        return (resolved, missing);
    }

    /// <summary>Rewrites a single output file in place.</summary>
    /// <param name="path">Absolute path to the HTML file.</param>
    /// <param name="registry">Registry to resolve against.</param>
    /// <returns>True when the file contained at least one marker.</returns>
    public static bool RewriteOne(in FilePath path, AutorefsRegistry registry)
    {
        ArgumentException.ThrowIfNullOrEmpty(path.Value);

        // BCL boundary — File.ReadAllBytes / WriteAllBytes take string only.
        var source = File.ReadAllBytes(path.Value);
        if (source.AsSpan().IndexOf(AutorefScanner.Marker) < 0)
        {
            return false;
        }

        using var rental = PageBuilderPool.Rent(source.Length);
        var sink = rental.Writer;
        _ = RewriteSpan(source, registry, sink);
        File.WriteAllBytes(path.Value, sink.WrittenSpan);
        return true;
    }

    /// <summary>Streams a rewrite of <paramref name="source"/> bytes into <paramref name="sink"/>.</summary>
    /// <param name="source">UTF-8 input.</param>
    /// <param name="registry">Registry to resolve against.</param>
    /// <param name="sink">Writer to receive the rewritten bytes.</param>
    /// <returns>True when at least one marker was substituted.</returns>
    public static bool RewriteSpan(ReadOnlySpan<byte> source, AutorefsRegistry registry, IBufferWriter<byte> sink)
    {
        RewriteTotals totals = default;
        return RewriteSpanCore(source, registry, sink, null, default, ref totals);
    }

    /// <summary>Streams a rewrite of <paramref name="source"/> into <paramref name="sink"/>, emitting per-reference log events.</summary>
    /// <param name="source">UTF-8 input.</param>
    /// <param name="registry">Registry to resolve against.</param>
    /// <param name="sink">Writer to receive the rewritten bytes.</param>
    /// <param name="logger">Logger for per-reference events.</param>
    /// <param name="sourcePage">Page identifier surfaced in unresolved warnings.</param>
    /// <returns>Resolved and missing reference counts.</returns>
    public static RewriteTotals RewriteSpan(
        ReadOnlySpan<byte> source,
        AutorefsRegistry registry,
        IBufferWriter<byte> sink,
        ILogger logger,
        in FilePath sourcePage)
    {
        RewriteTotals totals = default;
        _ = RewriteSpanCore(source, registry, sink, logger, sourcePage, ref totals);
        return totals;
    }

    /// <summary>Rewrites a single file in place, accumulating resolved/missing counts and emitting log events.</summary>
    /// <param name="path">Absolute path to the HTML file.</param>
    /// <param name="registry">Registry to resolve against.</param>
    /// <param name="logger">Logger for per-reference events.</param>
    /// <param name="totals">Resolved + missing counters threaded across files.</param>
    private static void RewriteOneLogged(
        in FilePath path,
        AutorefsRegistry registry,
        ILogger logger,
        ref RewriteTotals totals)
    {
        var source = File.ReadAllBytes(path.Value);
        if (source.AsSpan().IndexOf(AutorefScanner.Marker) < 0)
        {
            return;
        }

        FilePath sourcePage = path.FileName;
        using var rental = PageBuilderPool.Rent(source.Length);
        var sink = rental.Writer;
        _ = RewriteSpanCore(source, registry, sink, logger, sourcePage, ref totals);
        File.WriteAllBytes(path.Value, sink.WrittenSpan);
    }

    /// <summary>Scan-and-substitute loop; logging fires only when <paramref name="logger"/> is non-null.</summary>
    /// <param name="source">UTF-8 input.</param>
    /// <param name="registry">Registry to resolve against.</param>
    /// <param name="sink">Output sink.</param>
    /// <param name="logger">Optional logger; null disables per-reference events.</param>
    /// <param name="sourcePage">Page identifier surfaced in unresolved warnings.</param>
    /// <param name="totals">Resolved / missing accumulator.</param>
    /// <returns>True when at least one marker was substituted.</returns>
    private static bool RewriteSpanCore(
        ReadOnlySpan<byte> source,
        AutorefsRegistry registry,
        IBufferWriter<byte> sink,
        ILogger? logger,
        in FilePath sourcePage,
        ref RewriteTotals totals)
    {
        var changed = false;
        var cursor = 0;
        while (cursor < source.Length)
        {
            if (!AutorefScanner.TryFindNext(source, cursor, out var match))
            {
                sink.Write(source[cursor..]);
                break;
            }

            sink.Write(source[cursor..match.MarkerStart]);
            EmitOneMatch(source, in match, registry, sink, logger, sourcePage, ref totals);
            changed = true;
            cursor = match.IdEnd;
        }

        return changed;
    }

    /// <summary>Emits one matched <c>@autoref:ID</c>; on a miss writes <c>#</c>.</summary>
    /// <param name="source">UTF-8 input.</param>
    /// <param name="match">Match offsets covering the marker + ID.</param>
    /// <param name="registry">Registry to resolve against.</param>
    /// <param name="sink">Output sink.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="sourcePage">Page identifier for unresolved warnings.</param>
    /// <param name="totals">Resolved / missing accumulator.</param>
    private static void EmitOneMatch(
        ReadOnlySpan<byte> source,
        in AutorefMatch match,
        AutorefsRegistry registry,
        IBufferWriter<byte> sink,
        ILogger? logger,
        in FilePath sourcePage,
        ref RewriteTotals totals)
    {
        var id = source[match.IdStart..match.IdEnd];
        if (!id.IsEmpty && TryWriteResolved(id, registry, sink, logger))
        {
            totals = totals with { Resolved = totals.Resolved + 1 };
            return;
        }

        // Unresolved marker → emit '#' (no-op same-page anchor) instead of the literal marker bytes.
        // The browser renders a clickable link that scrolls to top rather than 404-ing on
        // the literal '@autoref:T:Foo' URL, and the link validator's same-page-anchor branch
        // sees an empty target + empty fragment and skips it. Diagnostic still goes to the log
        // so the missing reference is surfaced for the maintainer to fix.
        sink.Write("#"u8);
        totals = totals with { Missing = totals.Missing + 1 };
        if (logger is not null)
        {
            AutorefsLoggingHelper.LogReferenceUnresolved(logger, id, sourcePage);
        }
    }

    /// <summary>Tries to write the reference URL and log the same target when debug logging is enabled.</summary>
    /// <param name="id">UTF-8 reference ID.</param>
    /// <param name="registry">Registry to resolve against.</param>
    /// <param name="sink">Output sink.</param>
    /// <param name="logger">Optional diagnostic destination.</param>
    /// <returns>True when the registry resolved the ID.</returns>
    private static bool TryWriteResolved(ReadOnlySpan<byte> id, AutorefsRegistry registry, IBufferWriter<byte> sink, ILogger? logger)
    {
        if (logger is null || !logger.IsEnabled(LogLevel.Debug))
        {
            return registry.TryResolveInto(id, sink);
        }

        // Use one lookup for both output and diagnostics even if another page updates the registry.
        if (!registry.TryResolveIntoWithDiagnostic(id, sink, out var targetPath))
        {
            return false;
        }

        AutorefsLoggingHelper.LogReferenceResolved(logger, id, targetPath);
        return true;
    }
}
