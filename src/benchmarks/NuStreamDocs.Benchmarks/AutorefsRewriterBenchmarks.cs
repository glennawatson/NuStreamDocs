// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Autorefs;
using NuStreamDocs.Common;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures in-memory and on-disk HTML rewriting with resolved and unresolved references.</summary>
[DebuggerDisplay("AutorefsRewriterBenchmarks: Root={_root}")]
[ShortRunJob]
[MemoryDiagnoser]
public class AutorefsRewriterBenchmarks
{
    /// <summary>Number of pages with cross-references in the directory workload.</summary>
    private const int PageCount = 32;

    /// <summary>Number of link groups in each cross-reference page.</summary>
    private const int LinkGroupsPerPage = 16;

    /// <summary>Number of known targets in each link group.</summary>
    private const int ResolvedLinksPerGroup = 2;

    /// <summary>Logger that enables reference diagnostics without a logging provider.</summary>
    private static readonly ILogger Logger = new DiagnosticSink();

    /// <summary>Known anchors shared across rewrites.</summary>
    private readonly AutorefsRegistry _registry = new();

    /// <summary>Output directory owned by the fixture.</summary>
    private DirectoryPath _root;

    /// <summary>Pages that must be restored before each on-disk rewrite.</summary>
    private FilePath[] _pages = [];

    /// <summary>Original HTML with both known and missing targets.</summary>
    private byte[] _source = [];

    /// <summary>Caller-owned writer for the in-memory workload.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Creates and validates the HTML and anchor fixtures.</summary>
    /// <returns>The asynchronous setup.</returns>
    /// <exception cref="InvalidDataException">A rewrite does not match the expected output.</exception>
    [GlobalSetup]
    public async Task Setup()
    {
        _root = Directory.CreateTempSubdirectory("nstd-autorefs-rewrite-").FullName;
        var guide = (_root / "guide").Create();
        _pages = new FilePath[PageCount];
        for (var i = 0; i < _pages.Length; i++)
        {
            _pages[i] = guide.File(StringCompose.ConcatInt("page-", i, ".html"));
        }

        var unchanged = "<p>No cross-references on this page.</p>"u8.ToArray();
        var unchangedPage = _root.File("about.html");
        await unchangedPage.WriteAllBytesAsync(unchanged, CancellationToken.None).ConfigureAwait(false);

        _registry.Register("Widget.Member"u8, "guide/reference.html"u8.ToArray(), "usage"u8);
        _registry.Register("Runner"u8, "guide/runner.html"u8.ToArray(), []);
        _source = CreatePage("""
            <p><a href="@autoref:Widget.Member">Widget</a>, <a href="@autoref:Runner">Runner</a>, and <a href="@autoref:Missing">Missing</a>.</p>
            """u8);
        var expected = CreatePage("""
            <p><a href="guide/reference.html#usage">Widget</a>, <a href="guide/runner.html">Runner</a>, and <a href="#">Missing</a>.</p>
            """u8);
        _output = new(expected.Length);

        if (!RewriteSpan() || !_output.WrittenSpan.SequenceEqual(expected))
        {
            throw new InvalidDataException("Expected the in-memory page to contain the resolved links and the missing-target fallback.");
        }

        await RestorePage().ConfigureAwait(false);
        if (!RewriteOne())
        {
            throw new InvalidDataException("Expected the single file to be rewritten.");
        }

        await VerifyFileAsync(_pages[0], expected, CancellationToken.None).ConfigureAwait(false);
        await RestoreSite().ConfigureAwait(false);
        if (RewriteAll() != PageCount)
        {
            throw new InvalidDataException("Expected every file with a cross-reference to be rewritten.");
        }

        await VerifyFileAsync(_pages[^1], expected, CancellationToken.None).ConfigureAwait(false);
        await RestoreSite().ConfigureAwait(false);
        const int groups = PageCount * LinkGroupsPerPage;
        if (RewriteAllWithDiagnostics() != (ResolvedLinksPerGroup * groups, groups))
        {
            throw new InvalidDataException("Expected two resolved and one missing reference per link group.");
        }

        await VerifyFileAsync(_pages[^1], expected, CancellationToken.None).ConfigureAwait(false);
        await VerifyFileAsync(unchangedPage, unchanged, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Restores the original markers in the file measured by the single-page workload.</summary>
    /// <returns>The asynchronous file reset.</returns>
    [IterationSetup(Target = nameof(RewriteOne))]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RestorePage() => _pages[0].WriteAllBytesAsync(_source, CancellationToken.None);

    /// <summary>Restores the original markers before measuring the directory rewrite.</summary>
    /// <returns>The asynchronous file resets.</returns>
    [IterationSetup(Targets = [nameof(RewriteAll), nameof(RewriteAllWithDiagnostics)])]
    public async Task RestoreSite()
    {
        for (var i = 0; i < _pages.Length; i++)
        {
            await _pages[i].WriteAllBytesAsync(_source, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Removes the output directory owned by this fixture.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _root.DeleteRecursive(true);

    /// <summary>Rewrites one HTML page into a reusable writer with diagnostics disabled.</summary>
    /// <returns>Whether any references were rewritten.</returns>
    [Benchmark]
    public bool RewriteSpan()
    {
        _output.ResetWrittenCount();
        return AutorefsRewriter.RewriteSpan(_source, _registry, _output);
    }

    /// <summary>Reads, rewrites, and replaces one HTML file.</summary>
    /// <returns>Whether the file was rewritten.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool RewriteOne() => AutorefsRewriter.RewriteOne(_pages[0], _registry);

    /// <summary>Rewrites the site directory without diagnostics.</summary>
    /// <returns>The number of files rewritten.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int RewriteAll() => AutorefsRewriter.RewriteAll(_root, _registry);

    /// <summary>Rewrites the site directory with resolved and unresolved diagnostics enabled.</summary>
    /// <returns>The number of resolved and missing references.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (int Resolved, int Missing) RewriteAllWithDiagnostics() => AutorefsRewriter.RewriteAll(_root, _registry, Logger);

    /// <summary>Builds an HTML page with repeated cross-reference groups.</summary>
    /// <param name="linkGroup">HTML for one group.</param>
    /// <returns>The page bytes.</returns>
    private static byte[] CreatePage(ReadOnlySpan<byte> linkGroup)
    {
        var start = "<!doctype html><html><body><main>\n"u8;
        var end = "</main></body></html>"u8;
        var writer = new ArrayBufferWriter<byte>(start.Length + (linkGroup.Length * LinkGroupsPerPage) + end.Length);
        writer.Write(start);
        for (var i = 0; i < LinkGroupsPerPage; i++)
        {
            writer.Write(linkGroup);
        }

        writer.Write(end);
        return writer.WrittenSpan.ToArray();
    }

    /// <summary>Checks the output bytes written by an on-disk benchmark.</summary>
    /// <param name="file">The output file.</param>
    /// <param name="expected">The expected HTML bytes.</param>
    /// <param name="cancellationToken">Cancellation token for the file read.</param>
    /// <returns>The asynchronous check.</returns>
    /// <exception cref="InvalidDataException">The file differs from the expected HTML.</exception>
    private static async Task VerifyFileAsync(FilePath file, byte[] expected, CancellationToken cancellationToken)
    {
        var actual = await file.ReadAllBytesAsync(cancellationToken).ConfigureAwait(false);
        if (!actual.AsSpan().SequenceEqual(expected))
        {
            throw new InvalidDataException("The on-disk rewrite did not produce the expected HTML.");
        }
    }

    /// <summary>Accepts debug and warning events without formatting or forwarding them.</summary>
    private sealed class DiagnosticSink : ILogger
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => logLevel is LogLevel.Debug or LogLevel.Warning;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
        }
    }
}
