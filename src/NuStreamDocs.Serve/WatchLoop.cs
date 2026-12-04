// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Threading.Channels;
using NuStreamDocs.Common;
using NuStreamDocs.Serve.Logging;

namespace NuStreamDocs.Serve;

/// <summary>Watches a directory and coalesces bursts of file-system events into debounced rebuild triggers.</summary>
internal sealed class WatchLoop : IDisposable
{
    /// <summary>Sentinel path surfaced to callers after an OS-buffer overflow so they can do a full rebuild.</summary>
    public const string OverflowSentinel = "<<watcher-overflow>>";

    /// <summary>OS-level event buffer in bytes.</summary>
    private const int InternalBufferBytes = 64 * 1024;

    /// <summary>Output directory whose events we ignore (so the build doesn't trigger itself).</summary>
    private readonly DirectoryPath? _ignoreRoot;

    /// <summary>Debounce window in milliseconds.</summary>
    private readonly int _debounceMs;

    /// <summary>Logger for watch events.</summary>
    private readonly ILogger _logger;

    /// <summary>Unbounded channel of raw file-system events.</summary>
    private readonly Channel<FilePath> _events;

    /// <summary>The underlying watcher; lifetime matches this loop.</summary>
    private readonly FileSystemWatcher _watcher;

    /// <summary>Path-segment names whose presence anywhere in an event path skips the event.</summary>
    private readonly string[] _ignoredSegments;

    /// <summary>Initializes a new instance of the <see cref="WatchLoop"/> class and starts watching <paramref name="inputRoot"/>.</summary>
    /// <param name="inputRoot">Absolute or relative input directory to watch.</param>
    /// <param name="ignoreRoot">Output directory whose events are filtered out; <c>null</c> to disable filtering.</param>
    /// <param name="debounceMs">Debounce window in milliseconds.</param>
    /// <param name="ignoredSegments">Path-segment names whose presence anywhere in an event path skips the event; <c>null</c> or empty disables segment filtering.</param>
    /// <param name="logger">Logger.</param>
    public WatchLoop(DirectoryPath inputRoot, DirectoryPath? ignoreRoot, int debounceMs, string[]? ignoredSegments, ILogger logger)
    {
        DirectoryPath fullInput = Path.GetFullPath(inputRoot.Value);
        if (ignoreRoot is { } root)
        {
            _ignoreRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root.Value));
        }

        _debounceMs = debounceMs;
        _ignoredSegments = ignoredSegments ?? [];
        _logger = logger;
        _events = Channel.CreateUnbounded<FilePath>(new() { SingleReader = true, SingleWriter = false });
        _watcher = new(fullInput)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName,
            InternalBufferSize = InternalBufferBytes,
            EnableRaisingEvents = true,
        };
        _watcher.Changed += OnEvent;
        _watcher.Created += OnEvent;
        _watcher.Deleted += OnEvent;
        _watcher.Renamed += OnEvent;
        _watcher.Error += OnError;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _watcher.EnableRaisingEvents = false;
        _watcher.Changed -= OnEvent;
        _watcher.Created -= OnEvent;
        _watcher.Deleted -= OnEvent;
        _watcher.Renamed -= OnEvent;
        _watcher.Error -= OnError;
        _watcher.Dispose();
        _ = _events.Writer.TryComplete();
    }

    /// <summary>Returns whether an absolute path is the given directory or one of its descendants.</summary>
    /// <param name="path">Absolute event path.</param>
    /// <param name="directory">Absolute ignored directory.</param>
    /// <returns>Whether the directory contains the path.</returns>
    internal static bool IsWithinDirectory(ReadOnlySpan<char> path, ReadOnlySpan<char> directory) =>
        path.StartsWith(directory, StringComparison.Ordinal)
        && (path.Length == directory.Length || Path.EndsInDirectorySeparator(directory) || IsSeparator(path[directory.Length]));

    /// <summary>Returns true when <paramref name="path"/> contains <paramref name="segment"/> bounded by directory separators (or path ends).</summary>
    /// <param name="path">Absolute path span.</param>
    /// <param name="segment">Segment name to search for (no separators).</param>
    /// <returns>True when the segment is present as a complete directory or file-name component.</returns>
    internal static bool ContainsPathSegment(in ReadOnlySpan<char> path, ReadOnlySpan<char> segment)
    {
        var cursor = 0;
        while (cursor < path.Length)
        {
            var hit = path[cursor..].IndexOf(segment, StringComparison.Ordinal);
            if (hit < 0)
            {
                return false;
            }

            var matchStart = cursor + hit;
            var matchEnd = matchStart + segment.Length;
            var leftBoundary = matchStart is 0 || IsSeparator(path[matchStart - 1]);
            var rightBoundary = matchEnd >= path.Length || IsSeparator(path[matchEnd]);
            if (leftBoundary && rightBoundary)
            {
                return true;
            }

            cursor = matchStart + 1;
        }

        return false;
    }

    /// <summary>Accumulates events until cancellation or until the debounce interval passes without another event.</summary>
    /// <param name="reader">Channel reader.</param>
    /// <param name="batch">Accumulator that the caller already seeded with the first event.</param>
    /// <param name="debounceMs">Debounce interval in milliseconds.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Async task that completes when the debounce window expires.</returns>
    internal static async Task DrainDebounceWindowAsync(
        ChannelReader<FilePath> reader,
        HashSet<FilePath> batch,
        int debounceMs,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(debounceMs);
            try
            {
                var next = await reader.ReadAsync(deadline.Token).ConfigureAwait(false);
                _ = batch.Add(next);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Streams debounced rebuild signals; each yielded element carries the unique paths that changed in the window.</summary>
    /// <param name="cancellationToken">Cancellation token; cancellation gracefully ends the stream.</param>
    /// <returns>Async stream of debounced change-set tickets.</returns>
    internal async IAsyncEnumerable<HashSet<FilePath>> WaitAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var reader = _events.Reader;
        while (!cancellationToken.IsCancellationRequested)
        {
            FilePath first;
            try
            {
                first = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }

            HashSet<FilePath> batch = [first];
            await DrainDebounceWindowAsync(reader, batch, _debounceMs, cancellationToken).ConfigureAwait(false);
            yield return batch;
        }
    }

    /// <summary>Requests a full rebuild after a filesystem watcher error.</summary>
    /// <param name="sender">Source of the error event.</param>
    /// <param name="e">Watcher error.</param>
    internal void OnError(object sender, ErrorEventArgs e)
    {
        ServeLoggingHelper.LogWatchError(_logger, e.GetException());
        _ = _events.Writer.TryWrite(OverflowSentinel);
    }

    /// <summary>True for either ASCII path separator.</summary>
    /// <param name="c">Candidate char.</param>
    /// <returns>True when <paramref name="c"/> is <c>/</c> or <c>\</c>.</returns>
    private static bool IsSeparator(char c) => c is '/' or '\\';

    /// <summary>Returns true when <paramref name="path"/> falls inside the ignored output root or contains an ignored path segment.</summary>
    /// <param name="path">Absolute path from the watcher.</param>
    /// <returns>True when the event should be dropped.</returns>
    private bool ShouldIgnore(ReadOnlySpan<char> path)
    {
        if (_ignoreRoot is { } root && IsWithinDirectory(path, root))
        {
            return true;
        }

        if (_ignoredSegments.Length is 0)
        {
            return false;
        }

        for (var i = 0; i < _ignoredSegments.Length; i++)
        {
            if (ContainsPathSegment(path, _ignoredSegments[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Queues the path reported by a file or directory change.</summary>
    /// <param name="sender">Sender.</param>
    /// <param name="e">Event args.</param>
    private void OnEvent(object sender, FileSystemEventArgs e)
    {
        if (ShouldIgnore(e.FullPath))
        {
            return;
        }

        ServeLoggingHelper.LogWatchEvent(_logger, e.ChangeType, e.FullPath);
        _ = _events.Writer.TryWrite(e.FullPath);
    }
}
