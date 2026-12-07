// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;

namespace NuStreamDocs.Plugins;

/// <summary>
/// Thread-safe collector for <see cref="SyntheticPage"/> entries that discovery-phase plugins
/// register instead of writing intermediate <c>.md</c> files into the source folder. After
/// the discover phase completes the build pipeline drains generated pages before source
/// pages. Generated output takes precedence over a source page at the same destination;
/// the source page is ignored with a warning and its file is preserved.
/// Plugins that produce a small known set of pages add eagerly;
/// plugins that emit many pages register a stream so the pipeline pulls one page at a time
/// and lets each render before reading the next.
/// </summary>
[System.Diagnostics.DebuggerDisplay("SyntheticPageSink: {Count}")]
public sealed class SyntheticPageSink
{
    /// <summary>Backing collection. <see cref="ConcurrentBag{T}"/> because plugin discover hooks may run concurrently in future and registration order is irrelevant.</summary>
    private readonly ConcurrentBag<SyntheticPage> _pages = [];

    /// <summary>Registered async streams; drained after the eager bag.</summary>
    private ConcurrentBag<IAsyncEnumerable<SyntheticPage>>? _streams;

    /// <summary>Physical destinations for pages whose escaped URL differs from their literal filename.</summary>
    private Dictionary<SyntheticPage, FilePath>? _explicitOutputs;

    /// <summary>Gets the count of eagerly-added synthetic pages.</summary>
    public int Count => _pages.Count;

    /// <summary>Gets the number of registered streams the pipeline will drain after the eager bag.</summary>
    public int StreamCount => _streams?.Count ?? 0;

    /// <summary>Adds <paramref name="page"/> to the sink.</summary>
    /// <param name="page">The synthetic page to register.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(in SyntheticPage page) => _pages.Add(page);

    /// <summary>Adds a synthetic page with the given relative path and markdown bytes.</summary>
    /// <param name="relativePath">Forward-slashed path relative to the input root.</param>
    /// <param name="markdownBytes">UTF-8 markdown source.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(in FilePath relativePath, byte[] markdownBytes) =>
        _pages.Add(new(relativePath, markdownBytes));

    /// <summary>Renders Markdown to an exact site-relative filename without applying the directory URL policy.</summary>
    /// <param name="relativeOutputPath">Forward-slashed relative path without empty or traversal segments.</param>
    /// <param name="markdownBytes">UTF-8 Markdown for the generated page.</param>
    /// <returns>The escaped route used by page plugins and links.</returns>
    /// <exception cref="ArgumentException">The destination is empty, absolute, or contains a traversal segment.</exception>
    public FilePath AddAtOutputPath(in FilePath relativeOutputPath, byte[] markdownBytes)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativeOutputPath.Value);
        var physical = relativeOutputPath.Value;
        ValidateOutputPath(relativeOutputPath);

        var escaped = EscapePath(physical);

        if (escaped.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            // Keep a literal .md destination distinct from an input Markdown page in routing plugins.
            escaped = string.Concat(escaped.AsSpan(0, escaped.Length - ".md".Length), "%2E", escaped.AsSpan(escaped.Length - "md".Length));
        }

        var page = new SyntheticPage(escaped, markdownBytes);
        if (page.RelativePath != relativeOutputPath)
        {
            lock (_pages)
            {
                (_explicitOutputs ??= [])[page] = relativeOutputPath;
            }
        }

        Add(page);
        return page.RelativePath;
    }

    /// <summary>Registers an async stream the pipeline will drain after the eager bag is consumed.</summary>
    /// <param name="stream">A lazy stream of pages; pulled one at a time so the producer can hold peak memory low.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RegisterStream(IAsyncEnumerable<SyntheticPage> stream) => LazyInitializer.EnsureInitialized(ref _streams).Add(stream);

    /// <summary>Returns the registered eagerly-added pages as an array snapshot.</summary>
    /// <returns>Snapshot array; safe to enumerate without further locking.</returns>
    public SyntheticPage[] Snapshot() => [.. _pages];

    /// <summary>Drains the sink — eager pages first, then each registered stream in turn.</summary>
    /// <param name="cancellationToken">Cancellation token observed between pages.</param>
    /// <returns>An async stream of every page registered with the sink.</returns>
    public async IAsyncEnumerable<SyntheticPage> DrainAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var page in _pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return page;
        }

        if (_streams is not { } streams)
        {
            yield break;
        }

        foreach (var stream in streams)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await foreach (var page in stream.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return page;
            }
        }
    }

    /// <summary>Gets the literal output path if routing needs a physical filename distinct from the public URL.</summary>
    /// <param name="page">Registered page.</param>
    /// <returns>The exact path, or an empty path to use the normal output policy.</returns>
    internal FilePath GetExplicitOutput(in SyntheticPage page)
    {
        if (Volatile.Read(ref _explicitOutputs) is not { } outputs)
        {
            return default;
        }

        lock (_pages)
        {
            return outputs.GetValueOrDefault(page);
        }
    }

    /// <summary>Rejects path components that could escape the publication root.</summary>
    /// <param name="relativeOutputPath">Proposed relative output path.</param>
    /// <exception cref="ArgumentException">The path is absolute, malformed, or traverses a parent directory.</exception>
    private static void ValidateOutputPath(in FilePath relativeOutputPath)
    {
        var path = relativeOutputPath.AsSpan();
        foreach (var range in path.Split('/'))
        {
            var part = path[range];
            if (part.IsEmpty || part is "." or ".." || part.IndexOfAny('\\', ':', '\0') >= 0)
            {
                throw new ArgumentException("Expected a site-relative file path.", nameof(relativeOutputPath));
            }
        }
    }

    /// <summary>Encodes filename characters without escaping directory separators.</summary>
    /// <param name="physical">A validated site-relative file path.</param>
    /// <returns>The escaped relative path.</returns>
    private static string EscapePath(string physical)
    {
        foreach (var character in physical)
        {
            if (char.IsAsciiLetterOrDigit(character) || character is '/' or '-' or '.' or '_' or '~')
            {
                continue;
            }

            return Uri.EscapeDataString(physical).Replace("%2F", "/", StringComparison.Ordinal);
        }

        return physical;
    }
}
