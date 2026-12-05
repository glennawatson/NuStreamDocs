// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.TableSort.Tests;

/// <summary>Behavior tests for <c>TableSortPlugin</c>.</summary>
public class TableSortPluginTests
{
    /// <summary>Marks where the plugin's assets are inserted.</summary>
    private const string HeadPlaceholder = "{HEAD}";

    /// <summary>Page with a table in the body.</summary>
    private const string PageWithTable = "<html><head><title>t</title>{HEAD}</head><body><table><thead><tr><th>A</th></tr></thead></table></body></html>";

    /// <summary>Page with no table in the body.</summary>
    private const string PageWithoutTable = "<html><head><title>t</title>{HEAD}</head><body><p>hi</p></body></html>";

    /// <summary>Number of static assets the plugin ships.</summary>
    private const int AssetCount = 2;

    /// <summary>Initial output capacity.</summary>
    private const int InitialOutputCapacity = 256;

    /// <summary>An opt-in table keeps its assets even when its configured class needs HTML escaping.</summary>
    /// <param name="cancellationToken">Cancellation for generated table pages.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PostRender_GeneratedTableClass_MatchesTheAttributeValue(CancellationToken cancellationToken)
    {
        const int Samples = 96;
        const int MaxWordLength = 18;
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxWordLength];
        var endings = Gen.OneOf(string.Empty, "&total", "\"total", "<total");
        await Gen.Select(labels, endings, Gen.Bool).SampleAsync(
            async (label, ending, marked) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var className = $"sorted-{label}{ending}";
                var plugin = new TableSortPlugin(TableSortOptions.OptIn with { SortableClass = Encoding.UTF8.GetBytes(className) });
                var css = marked ? WebUtility.HtmlEncode(className) : "plain-table";
                var page = $"""
                    <html><head><title>T</title>{HeadPlaceholder}</head><body><table class="wide {css}">
                    <thead><tr><th>C</th></tr></thead><tbody><tr><td>{label}</td></tr></tbody></table></body></html>
                    """;
                var bytes = Page(plugin, page);
                var needsRewrite = plugin.NeedsRewrite(bytes);
                await Assert.That(needsRewrite).IsEqualTo(!marked);
                var actual = needsRewrite ? Render(plugin, bytes) : bytes;
                var expected = page.Replace(HeadPlaceholder, marked ? HeadOf(plugin) : string.Empty, StringComparison.Ordinal);
                await Assert.That(Encoding.UTF8.GetString(actual)).IsEqualTo(expected);
            },
            iter: Samples);
    }

    /// <summary>Verifies the plugin name is stable.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Name_IsStable() =>
        await Assert.That(new TableSortPlugin().Name.SequenceEqual("table-sort"u8)).IsTrue();

    /// <summary>Verifies pruning runs after the theme has emitted the head.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRenderPriority_MatchesLateStylesheetPruning() =>
        await Assert.That(new TableSortPlugin().PostRenderPriority).IsEqualTo(PageStylesheetPruner.PostRenderPriority);

    /// <summary>Verifies the head extra links the script and stylesheet and carries the options.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HeadExtra_LinksAssetsAndCarriesOptions()
    {
        var head = HeadOf(new());
        await Assert.That(head).Contains("<script defer src=\"/assets/javascripts/nstd-table-sort.js\"");
        await Assert.That(head).Contains("href=\"/assets/stylesheets/nstd-table-sort.css\"");
        await Assert.That(head).Contains("data-all=\"true\"");
        await Assert.That(head).Contains("data-sortable-class=\"sortable\"");
        await Assert.That(head).Contains("data-no-sort-class=\"no-sort\"");
    }

    /// <summary>Verifies class names are escaped inside the attributes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HeadExtra_EscapesClassNames()
    {
        var options = TableSortOptions.Default with { SortableClass = [.. "a\"b"u8] };
        await Assert.That(HeadOf(new(options))).Contains("data-sortable-class=\"a&quot;b\"");
    }

    /// <summary>Verifies the opt-in options switch off the all-tables flag.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HeadExtra_OptInSetsAllFalse() =>
        await Assert.That(HeadOf(new(TableSortOptions.OptIn))).Contains("data-all=\"false\"");

    /// <summary>Verifies the script and stylesheet are shipped as static assets.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StaticAssets_ShipScriptAndStylesheet()
    {
        var assets = new TableSortPlugin().StaticAssets;
        await Assert.That(assets.Length).IsEqualTo(AssetCount);
        await Assert.That(assets[0].Path.Value).IsEqualTo("assets/javascripts/nstd-table-sort.js");
        await Assert.That(assets[1].Path.Value).IsEqualTo("assets/stylesheets/nstd-table-sort.css");
    }

    /// <summary>Verifies the script covers the accessibility and re-bind contract.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Script_HandlesAriaSortCollationAndPageLoad()
    {
        var script = Encoding.UTF8.GetString(new TableSortPlugin().StaticAssets[0].Bytes);
        await Assert.That(script).Contains("aria-sort");
        await Assert.That(script).Contains("createElement(\"button\")");
        await Assert.That(script).Contains("numeric: true");
        await Assert.That(script).Contains("nstd:page-load");
    }

    /// <summary>Verifies a page without a table loses the head fragment.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRender_PageWithoutTable_RemovesAssets()
    {
        TableSortPlugin plugin = new();
        var page = Page(plugin, PageWithoutTable);
        await Assert.That(plugin.NeedsRewrite(page)).IsTrue();
        var output = Encoding.UTF8.GetString(Render(plugin, page));
        await Assert.That(output).DoesNotContain("nstd-table-sort");
        await Assert.That(output).Contains("<title>t</title></head>");
    }

    /// <summary>Verifies a page with a table keeps the head fragment.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRender_PageWithTable_KeepsAssets()
    {
        TableSortPlugin plugin = new();
        await Assert.That(plugin.NeedsRewrite(Page(plugin, PageWithTable))).IsFalse();
    }

    /// <summary>Verifies the opt-in mode keeps assets only when the sortable class is in the body.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NeedsRewrite_OptIn_RequiresSortableClass()
    {
        TableSortPlugin plugin = new(TableSortOptions.OptIn);
        var plain = Page(plugin, PageWithTable);
        var marked = Page(plugin, PageWithTable.Replace("<table>", "<table class=\"sortable\">", StringComparison.Ordinal));
        await Assert.That(plugin.NeedsRewrite(plain)).IsTrue();
        await Assert.That(plugin.NeedsRewrite(marked)).IsFalse();
    }

    /// <summary>Verifies a page without a head fragment is left alone.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NeedsRewrite_NoHeadFragment_ReturnsFalse() =>
        await Assert.That(new TableSortPlugin().NeedsRewrite("<html><head></head><body><p>x</p></body></html>"u8)).IsFalse();

    /// <summary>Verifies direct rendering of a fragment preserves it byte for byte when there are no links to prune.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRender_FragmentWithoutAssets_PreservesMarkup()
    {
        TableSortPlugin plugin = new();
        var html = "<p>Just a fragment</p>"u8.ToArray();

        await Assert.That(Render(plugin, html).AsSpan().SequenceEqual(html)).IsTrue();
    }

    /// <summary>Verifies the builder extensions register the plugin.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task UseTableSort_Registers()
    {
        await Assert.That(new DocBuilder().UseTableSort()).IsTypeOf<DocBuilder>();
        await Assert.That(new DocBuilder().UseTableSort(TableSortOptions.OptIn)).IsTypeOf<DocBuilder>();
    }

    /// <summary>Writes the plugin's head fragment to a string.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <returns>The head fragment.</returns>
    private static string HeadOf(TableSortPlugin plugin)
    {
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }

    /// <summary>Builds page bytes with the plugin's head fragment in the head.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="template">Page template with a head placeholder.</param>
    /// <returns>The page bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte[] Page(TableSortPlugin plugin, string template) =>
        Encoding.UTF8.GetBytes(template.Replace(HeadPlaceholder, HeadOf(plugin), StringComparison.Ordinal));

    /// <summary>Runs one post-render pass.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="html">Page bytes.</param>
    /// <returns>The rewritten bytes.</returns>
    private static byte[] Render(TableSortPlugin plugin, byte[] html)
    {
        ArrayBufferWriter<byte> output = new(InitialOutputCapacity);
        PagePostRenderContext context = new("p.md", default, html, output);
        IPagePostRenderPlugin postRender = plugin;
        postRender.PostRender(in context);
        return [.. output.WrittenSpan];
    }
}
