// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.TableSort;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the table-sort asset check and removal pass on themed HTML pages.</summary>
[DebuggerDisplay("TableSortBenchmarks: ParagraphCount={ParagraphCount}, RequireOptIn={RequireOptIn}")]
[ShortRunJob]
[MemoryDiagnoser]
public class TableSortBenchmarks
{
    /// <summary>Leaves room for the head fragment and HTML surrounding the paragraphs.</summary>
    private const int PageShellCapacity = 1024;

    /// <summary>Identifies the page when it passes through the pipeline.</summary>
    private static readonly FilePath PagePath = new("guide/results.md");

    /// <summary>Plugin configured for the current table-selection mode.</summary>
    private TableSortPlugin _plugin = null!;

    /// <summary>Page that needs its table-sort assets.</summary>
    private byte[] _sortablePage = [];

    /// <summary>Page without a table that qualifies for sorting.</summary>
    private byte[] _pageWithoutSortableTable = [];

    /// <summary>Output buffer reused for the post-render pass.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the number of paragraphs before the table position.</summary>
    [Params(1, 128)]
    public int ParagraphCount { get; set; }

    /// <summary>Gets or sets whether a table needs an explicit sortable class.</summary>
    [Params(false, true)]
    public bool RequireOptIn { get; set; }

    /// <summary>Prepares the plugin and HTML for both outcomes of the page check.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _plugin = new(RequireOptIn ? TableSortOptions.OptIn : TableSortOptions.Default);
        _sortablePage = CreatePage("<table class=\"sortable\"><tr><th>Result</th></tr><tr><td>Pass</td></tr></table>"u8);
        _pageWithoutSortableTable = CreatePage(RequireOptIn ? "<table><tr><th>Result</th></tr><tr><td>Pass</td></tr></table>"u8 : []);
        _output = new(_pageWithoutSortableTable.Length);
    }

    /// <summary>Checks a page whose table keeps the stylesheet and script in the head.</summary>
    /// <returns>Whether the pipeline needs to rewrite the page.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public bool ProbeSortableTable() => _plugin.NeedsRewrite(_sortablePage);

    /// <summary>Checks the page and prunes the stylesheet and script when no table qualifies.</summary>
    /// <returns>The number of UTF-8 bytes in the resulting page.</returns>
    [Benchmark]
    public int PruneUnusedAssets()
    {
        if (!_plugin.NeedsRewrite(_pageWithoutSortableTable))
        {
            return _pageWithoutSortableTable.Length;
        }

        _output.ResetWrittenCount();
        var context = new PagePostRenderContext(PagePath, default, _pageWithoutSortableTable, _output);
        _plugin.PostRender(in context);
        return _output.WrittenCount;
    }

    /// <summary>Builds a themed page with the plugin's own head fragments.</summary>
    /// <param name="tableMarkup">HTML to put after the prose, empty for a prose-only page.</param>
    /// <returns>UTF-8 HTML ready for the post-render check.</returns>
    private byte[] CreatePage(ReadOnlySpan<byte> tableMarkup)
    {
        var paragraph = "<p>Compare the recorded results against the expected values.</p>"u8;
        var html = new ArrayBufferWriter<byte>((paragraph.Length * ParagraphCount) + tableMarkup.Length + PageShellCapacity);
        html.Write("<!DOCTYPE html><html><head><title>Results</title>"u8);
        _plugin.WriteHeadExtra(html);
        html.Write("</head><body><main>"u8);
        for (var index = 0; index < ParagraphCount; index++)
        {
            html.Write(paragraph);
        }

        html.Write(tableMarkup);
        html.Write("</main></body></html>"u8);
        return html.WrittenSpan.ToArray();
    }
}
