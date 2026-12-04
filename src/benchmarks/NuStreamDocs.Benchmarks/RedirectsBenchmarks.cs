// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Redirects;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures redirect discovery, merging, and output to a fresh build directory.</summary>
[DebuggerDisplay("RedirectsBenchmarks: PageCount={PageCount}, IncludeRedirects={IncludeRedirects}")]
[ShortRunJob]
[MemoryDiagnoser]
public class RedirectsBenchmarks
{
    /// <summary>Source paths and Markdown for the generated site.</summary>
    private (FilePath Path, byte[] Source)[] _pages = [];

    /// <summary>Options shared across iterations of the same workload.</summary>
    private RedirectsOptions _options;

    /// <summary>Plugin with no collected redirects at the start of each iteration.</summary>
    private RedirectsPlugin _plugin = null!;

    /// <summary>Finalization context for the current iteration.</summary>
    private BuildFinalizeContext _finalization;

    /// <summary>Gets or sets the number of pages scanned before finalization.</summary>
    [Params(1, 32)]
    public int PageCount { get; set; }

    /// <summary>Gets or sets whether the site declares redirects in settings and frontmatter.</summary>
    [Params(false, true)]
    public bool IncludeRedirects { get; set; }

    /// <summary>Generates page paths and frontmatter, including a conflict resolved by an explicit rule.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _options = IncludeRedirects
            ? RedirectsOptions.Default with { Redirects = [new([.. "/old/page-0/"u8], [.. "/guide/latest/"u8], false)] }
            : RedirectsOptions.Default;

        var plainSource = "---\ntitle: Guide\n---\n# Guide"u8.ToArray();
        _pages = new (FilePath Path, byte[] Source)[PageCount];
        for (var index = 0; index < PageCount; index++)
        {
            _pages[index] = (
                new(StringCompose.ConcatInt("guide/page-", index, ".md")),
                IncludeRedirects
                    ? Encoding.UTF8.GetBytes(StringCompose.ConcatInt("---\nredirect_from: ['/old/page-", index, "/', '/old/shared/']\n---\n# Guide"))
                    : plainSource);
        }
    }

    /// <summary>Prepares a new plugin and an empty output directory so redirects are written on each invocation.</summary>
    /// <returns>A task that completes when the plugin has been configured.</returns>
    [IterationSetup]
    public Task PrepareIteration()
    {
        DirectoryPath output = new(Path.Combine(
            Path.GetTempPath(),
            StringCompose.Concat("nstd-redirect-bench-", Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture))));
        _ = output.Create();
        _plugin = new(in _options);
        IPlugin[] plugins = [_plugin];
        _finalization = new(output, plugins);
        var configuration = new BuildConfigureContext(default, output, plugins, new()) { UseDirectoryUrls = true };
        return _plugin.ConfigureAsync(configuration, CancellationToken.None).AsTask();
    }

    /// <summary>Removes only the output directory owned by this benchmark iteration.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [IterationCleanup]
    public void CleanIteration() => _finalization.OutputRoot.DeleteRecursive(true);

    /// <summary>Collects frontmatter aliases and emits the applicable headers, redirects, and fallback pages.</summary>
    /// <returns>A task that completes when all applicable files are written.</returns>
    [Benchmark]
    public ValueTask ScanAndFinalize()
    {
        for (var index = 0; index < _pages.Length; index++)
        {
            var (path, source) = _pages[index];
            var context = new PageScanContext(path, source, default);
            _plugin.Scan(in context);
        }

        return _plugin.FinalizeAsync(_finalization, CancellationToken.None);
    }
}
