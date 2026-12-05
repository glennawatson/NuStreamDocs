// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Building;
using NuStreamDocs.Caching;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the incremental page path when a plugin scans saved HTML.</summary>
[DebuggerDisplay("Cached HTML: {HtmlBytes} bytes")]
[ShortRunJob]
[MemoryDiagnoser]
public class CachedPageScanBenchmarks
{
    /// <summary>Input Markdown already supplied by a discovery plugin.</summary>
    private static readonly byte[] Markdown = [.. "# Cached page"u8];

    /// <summary>Directory holding the saved page.</summary>
    private DirectoryPath _outputRoot;

    /// <summary>Path to the saved HTML.</summary>
    private FilePath _outputPath;

    /// <summary>Input and matching cached entry shared by iterations.</summary>
    private PageWorkItem _item;

    /// <summary>Dispatch registered for the cached page.</summary>
    private PerPageDispatch _dispatch;

    /// <summary>Gets or sets the byte length of the saved HTML.</summary>
    [Params(0, 512, 16_384, 131_072)]
    public int HtmlBytes { get; set; }

    /// <summary>Writes saved HTML and prepares the matching manifest entry.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _outputRoot = Directory.CreateTempSubdirectory("nustreamdocs-cached-scan-").FullName;
        _item = new(default, "page.md", PageFlags.None) { InMemorySource = Markdown };
        _outputPath = BuildPipelinePageProcessor.OutputPathFor(_outputRoot, _item.RelativePath, false);
        var html = new byte[HtmlBytes];
        html.AsSpan().Fill((byte)'.');
        File.WriteAllBytes(_outputPath, html);

        var digest = new byte[ContentHasher.DigestSize];
        ContentHasher.Hash(Markdown, digest);
        var previous = BuildManifest.Empty();
        previous.Replace([new(_item.RelativePath, digest, HtmlBytes)]);
        var phases = new PluginPhases { Scans = [new ValidateSavedHtml(HtmlBytes)] };
        _dispatch = new(phases, previous, new(), new(), []);
    }

    /// <summary>Deletes the saved page and its temporary directory.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => Directory.Delete(_outputRoot, recursive: true);

    /// <summary>Runs the incremental page path and checks that it used the cache.</summary>
    /// <returns>A task that completes after the scan succeeds.</returns>
    /// <exception cref="InvalidOperationException">The page was not a cache hit or had unexpected saved bytes.</exception>
    [Benchmark]
    public async ValueTask ScanCachedPage()
    {
        var (_, hit, _) = await BuildPipelinePageProcessor.ProcessOnePageAsync(_item, _outputRoot, _outputPath, _dispatch, default)
            .ConfigureAwait(false);
        if (!hit)
        {
            throw new InvalidOperationException("The prepared page was not a cache hit.");
        }
    }

    /// <summary>Checks the length and boundaries without growing the measured working set.</summary>
    /// <param name="expectedBytes">Number of saved bytes.</param>
    private sealed class ValidateSavedHtml(int expectedBytes) : IPageScanPlugin
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "validate-saved-html"u8;

        /// <inheritdoc/>
        public PluginPriority ScanPriority => PluginPriority.Normal;

        /// <inheritdoc/>
        public void Scan(in PageScanContext context)
        {
            var html = context.Html;
            if (html.Length != expectedBytes || (!html.IsEmpty && (html[0] != (byte)'.' || html[^1] != (byte)'.')))
            {
                throw new InvalidOperationException("The scan did not see the prepared HTML.");
            }
        }
    }
}
