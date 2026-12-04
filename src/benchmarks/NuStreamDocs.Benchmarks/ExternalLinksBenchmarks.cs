// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.ExternalLinks;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures external link detection and rewriting as the number of links on a page grows.</summary>
[DebuggerDisplay("ExternalLinksBenchmarks: ParagraphCount={ParagraphCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class ExternalLinksBenchmarks
{
    /// <summary>Allows room for the rewritten attributes and screen reader labels in one paragraph.</summary>
    private const int ExtraBytesPerParagraph = 512;

    /// <summary>Relative path of the benchmark page.</summary>
    private static readonly FilePath PagePath = new("guide/links.md");

    /// <summary>Post-render plugin configured to append an external-link icon.</summary>
    private readonly ExternalLinksPlugin _plugin = new(ExternalLinksOptions.Default with { AddIcon = true });

    /// <summary>Output buffer shared across rewrite invocations.</summary>
    private ArrayBufferWriter<byte> _sink = null!;

    /// <summary>HTML with no absolute links for the fast-reject prefilter.</summary>
    private byte[] _relativeLinks = [];

    /// <summary>HTML with absolute links that resolve to the configured site.</summary>
    private byte[] _sameHostLinks = [];

    /// <summary>HTML with external links, same-host links, and an explicit opt-out.</summary>
    private byte[] _mixedLinks = [];

    /// <summary>Gets or sets the number of paragraphs containing links in the HTML fixture.</summary>
    [Params(1, 64)]
    public int ParagraphCount { get; set; }

    /// <summary>Prepares fixtures with relative, same-host, and mixed links.</summary>
    /// <returns>A task that completes when the site host is configured.</returns>
    [GlobalSetup]
    public Task Setup()
    {
        _relativeLinks = Repeat("""<p>Read <a href="/guide/setup/">the setup guide</a> before starting.</p>"""u8, ParagraphCount);
        _sameHostLinks = Repeat("""<p>Read <a href="https://docs.example/guide/setup/">the setup guide</a> before starting.</p>"""u8, ParagraphCount);
        _mixedLinks = Repeat(
            """
            <p>Read <a href="https://docs.example/guide/setup/">the setup guide</a>.
            Follow <a href="https://external.example/reference/">the external reference</a> or
            <a href="//partners.example/tools/" rel="nofollow noopener" class="tool">the partner tools</a>.
            <a href="https://external.example/changelog/" class="no-external">Changelog</a></p>
            """u8,
            ParagraphCount);
        _sink = new(_mixedLinks.Length + (ExtraBytesPerParagraph * ParagraphCount));

        var configuration = new BuildConfigureContext(default, default, [_plugin], new()) { SiteUrl = [.. "https://docs.example/"u8] };
        return _plugin.ConfigureAsync(configuration, CancellationToken.None).AsTask();
    }

    /// <summary>Runs the prefilter on a page containing only relative links.</summary>
    /// <returns>Whether the pipeline needs to inspect the page for absolute links.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public bool ProbeRelativeLinks() => _plugin.NeedsRewrite(_relativeLinks);

    /// <summary>Scans absolute links to the configured site and copies the HTML without changes.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int PassThroughSameHostLinks() => Rewrite(_sameHostLinks);

    /// <summary>Rewrites external links while preserving same-host links and explicit opt-outs.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int RewriteMixedLinks() => Rewrite(_mixedLinks);

    /// <summary>Repeats an HTML fixture at the requested page size.</summary>
    /// <param name="fragment">HTML for one paragraph.</param>
    /// <param name="count">Number of paragraphs to write.</param>
    /// <returns>The UTF-8 bytes of the repeated fixture.</returns>
    private static byte[] Repeat(ReadOnlySpan<byte> fragment, int count)
    {
        var result = new byte[fragment.Length * count];
        for (var index = 0; index < count; index++)
        {
            fragment.CopyTo(result.AsSpan(index * fragment.Length));
        }

        return result;
    }

    /// <summary>Runs a rewrite using the preallocated output buffer.</summary>
    /// <param name="html">The rendered HTML to pass to the plugin.</param>
    /// <returns>The number of UTF-8 bytes written.</returns>
    private int Rewrite(ReadOnlySpan<byte> html)
    {
        _sink.ResetWrittenCount();
        var context = new PagePostRenderContext(PagePath, default, html, _sink);
        _plugin.PostRender(in context);
        return _sink.WrittenCount;
    }
}
