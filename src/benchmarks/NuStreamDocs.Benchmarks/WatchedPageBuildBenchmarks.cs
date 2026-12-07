// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;
using NuStreamDocs.Serve;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures a real editor save, watcher debounce, and rebuild of the edited page.</summary>
[DebuggerDisplay("WatchedPageBuildBenchmarks")]
[ShortRunJob]
[MemoryDiagnoser]
public class WatchedPageBuildBenchmarks
{
    /// <summary>Short debounce window for grouping the physical save's native file notifications.</summary>
    private const int DebounceMilliseconds = 2;

    /// <summary>Maximum wait for a usable filesystem notification.</summary>
    private const int NotificationTimeoutSeconds = 30;

    /// <summary>Root owning the watched input and independent output tree.</summary>
    private DirectoryInfo _root = null!;

    /// <summary>The watched documents directory.</summary>
    private string _input = string.Empty;

    /// <summary>Authored source rewritten on each save.</summary>
    private string _file = string.Empty;

    /// <summary>Builder reused for successive saves.</summary>
    private DocBuilder _builder = null!;

    /// <summary>Rebuild edition, alternated to keep every save a real edit.</summary>
    private bool _revised;

    /// <summary>Creates the watched tree and verifies a saved edit reaches the published article.</summary>
    /// <returns>The setup operation.</returns>
    /// <exception cref="InvalidDataException">The edited content was not published.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _root = Directory.CreateTempSubdirectory("nstd-watch-build-");
        _input = _root.CreateSubdirectory("docs").FullName;
        _file = Path.Combine(_input, "index.md");
        var output = _root.CreateSubdirectory("site").FullName;
        _builder = new DocBuilder().WithInput(_input).WithOutput(output);
        _ = await EditAndRebuildAsync().ConfigureAwait(false);
        var result = await File.ReadAllTextAsync(Path.Combine(output, "index.html"), CancellationToken.None).ConfigureAwait(false);
        if (!result.Contains("Revised edition", StringComparison.Ordinal))
        {
            throw new InvalidDataException("The observed save did not reach the published page.");
        }
    }

    /// <summary>Deletes the benchmark's input and output.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _root.Delete(recursive: true);

    /// <summary>Saves a new edition and rebuilds only after the production watcher signals a change batch.</summary>
    /// <returns>The number of published pages.</returns>
    /// <exception cref="IOException">The watcher ended without observing the save.</exception>
    [Benchmark]
    public async Task<int> EditAndRebuildAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(NotificationTimeoutSeconds));
        using var watcher = new WatchLoop(_input, null, DebounceMilliseconds, [], NullLogger.Instance);
        _revised = !_revised;
        await File.WriteAllTextAsync(_file, _revised ? "# Revised edition" : "# Original edition", timeout.Token).ConfigureAwait(false);
        await foreach (var batch in watcher.WaitAsync(timeout.Token).ConfigureAwait(false))
        {
            if (batch.Contains(_file))
            {
                return await _builder.BuildAsync(timeout.Token).ConfigureAwait(false);
            }
        }

        throw new IOException("No change event arrived for the saved article.");
    }
}
