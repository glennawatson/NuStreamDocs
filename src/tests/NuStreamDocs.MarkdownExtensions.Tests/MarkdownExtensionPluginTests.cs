// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.MarkdownExtensions.Abbr;
using NuStreamDocs.MarkdownExtensions.Admonitions;
using NuStreamDocs.MarkdownExtensions.AttrList;
using NuStreamDocs.MarkdownExtensions.CaretTilde;
using NuStreamDocs.MarkdownExtensions.CheckList;
using NuStreamDocs.MarkdownExtensions.CriticMarkup;
using NuStreamDocs.MarkdownExtensions.DefList;
using NuStreamDocs.MarkdownExtensions.Details;
using NuStreamDocs.MarkdownExtensions.Footnotes;
using NuStreamDocs.MarkdownExtensions.InlineHilite;
using NuStreamDocs.MarkdownExtensions.Mark;
using NuStreamDocs.MarkdownExtensions.MdInHtml;
using NuStreamDocs.MarkdownExtensions.Snippets;
using NuStreamDocs.MarkdownExtensions.Tables;
using NuStreamDocs.MarkdownExtensions.Tabs;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Lifecycle / registration tests for every common Markdown-extension plugin.</summary>
public class MarkdownExtensionPluginTests
{
    /// <summary>Returns the extensions with their respective candidate markup.</summary>
    /// <returns>A plugin factory and a sample that requires its preprocessing.</returns>
    public static IEnumerable<(Func<IPagePreRenderPlugin> CreatePlugin, string Source)> MarkerCases()
    {
        yield return (static () => new AbbrPlugin(), "*[API]: interface");
        yield return (static () => new AdmonitionPlugin(), "!!! note");
        yield return (static () => new CaretTildePlugin(), "x^2^");
        yield return (static () => new CheckListPlugin(), "- [x] completed");
        yield return (static () => new CriticMarkupPlugin(), "{++inserted++}");
        yield return (static () => new DefListPlugin(), "Term\n: Definition");
        yield return (static () => new DetailsPlugin(), "??? note");
        yield return (static () => new FootnotesPlugin(), "see this[^note]");
        yield return (static () => new InlineHilitePlugin(), "Use `#!sh echo hello`");
        yield return (static () => new MarkPlugin(), "This is ==marked==");
        yield return (static () => new SnippetsPlugin(), "--8<-- \"snippet.md\"");
        yield return (static () => new TablesPlugin(), "| column |");
        yield return (static () => new TabsPlugin(), "=== \"Linux\"");
    }

    /// <summary>The preprocessors skip ordinary prose but accept their own opening markers.</summary>
    /// <param name="createPlugin">Factory for the plugin under test.</param>
    /// <param name="source">Markdown containing the plugin's marker.</param>
    /// <returns>Async test.</returns>
    [Test]
    [MethodDataSource(nameof(MarkerCases))]
    public async Task MarkerProbeDistinguishesMarkupFromOrdinaryProse(Func<IPagePreRenderPlugin> createPlugin, string source)
    {
        var plugin = createPlugin();
        await Assert.That(plugin.NeedsRewrite("Just a paragraph."u8)).IsFalse();
        await Assert.That(plugin.NeedsRewrite(Encoding.UTF8.GetBytes(source))).IsTrue();
    }

    /// <summary>Each plugin advertises a stable name.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PluginNamesAreStable()
    {
        await Assert.That(new AbbrPlugin().Name.SequenceEqual("abbr"u8)).IsTrue();
        await Assert.That(new AdmonitionPlugin().Name.SequenceEqual("admonitions"u8)).IsTrue();
        await Assert.That(new AttrListPlugin().Name.SequenceEqual("attr-list"u8)).IsTrue();
        await Assert.That(new CaretTildePlugin().Name.SequenceEqual("caret-tilde"u8)).IsTrue();
        await Assert.That(new CheckListPlugin().Name.SequenceEqual("checklist"u8)).IsTrue();
        await Assert.That(new CriticMarkupPlugin().Name.SequenceEqual("critic"u8)).IsTrue();
        await Assert.That(new DefListPlugin().Name.SequenceEqual("deflist"u8)).IsTrue();
        await Assert.That(new DetailsPlugin().Name.SequenceEqual("details"u8)).IsTrue();
        await Assert.That(new FootnotesPlugin().Name.SequenceEqual("footnotes"u8)).IsTrue();
        await Assert.That(new InlineHilitePlugin().Name.SequenceEqual("inlinehilite"u8)).IsTrue();
        await Assert.That(new MarkPlugin().Name.SequenceEqual("mark"u8)).IsTrue();
        await Assert.That(new MdInHtmlPlugin().Name.SequenceEqual("md_in_html"u8)).IsTrue();
        await Assert.That(new SnippetsPlugin().Name.SequenceEqual("snippets"u8)).IsTrue();
        await Assert.That(new TablesPlugin().Name.SequenceEqual("tables"u8)).IsTrue();
        await Assert.That(new TabsPlugin().Name.SequenceEqual("tabs"u8)).IsTrue();
    }

    /// <summary>Every preprocessor passes its source through to the rewriter.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreprocessorsRunWithoutThrowing()
    {
        ArrayBufferWriter<byte> sink = new();
        RunPreRender(new AbbrPlugin(), sink);
        RunPreRender(new AdmonitionPlugin(), sink);
        RunPreRender(new CaretTildePlugin(), sink);
        RunPreRender(new CheckListPlugin(), sink);
        RunPreRender(new CriticMarkupPlugin(), sink);
        RunPreRender(new DefListPlugin(), sink);
        RunPreRender(new DetailsPlugin(), sink);
        RunPreRender(new FootnotesPlugin(), sink);
        RunPreRender(new InlineHilitePlugin(), sink);
        RunPreRender(new MarkPlugin(), sink);
        RunPreRender(new MdInHtmlPlugin(), sink);
        RunPreRender(new SnippetsPlugin(), sink);
        RunPreRender(new TablesPlugin(), sink);
        RunPreRender(new TabsPlugin(), sink);
        await Assert.That(sink.WrittenCount).IsGreaterThan(0);
    }

    /// <summary>Every <c>Use*()</c> builder extension registers and chains.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseEachRegisters()
    {
        var builder = new DocBuilder()
            .UseAdmonitions()
            .UseDetails()
            .UseTabs()
            .UseCheckLists()
            .UseMark()
            .UseCaretTilde()
            .UseCriticMarkup()
            .UseInlineHilite()
            .UseMarkdownInHtml()
            .UseDefinitionLists()
            .UseFootnotes()
            .UseSnippets()
            .UseTables()
            .UseAttrList();
        await Assert.That(builder).IsTypeOf<DocBuilder>();
    }

    /// <summary>UseCommonMarkdownExtensions chains every plugin in one call.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseCommonRegisters()
    {
        var builder = new DocBuilder().UseCommonMarkdownExtensions();
        await Assert.That(builder).IsTypeOf<DocBuilder>();
    }

    /// <summary>Verifies tabs accept an options transform and reject a missing transform.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task UseTabs_CustomOptions_RegistersAndReturnsBuilder()
    {
        var builder = new DocBuilder();
        var configured = builder.UseTabs(static options => options with { LinkTabs = true });

        await Assert.That(configured).IsSameReferenceAs(builder);
        await Assert.That(() => builder.UseTabs(null!)).Throws<ArgumentNullException>();
    }

    /// <summary>Verifies snippets run before normal plugins and inline extensions use the normal priority.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Priorities_RunSnippetsBeforeOrdinaryExtensions()
    {
        await Assert.That(new SnippetsPlugin().PreRenderPriority.Band).IsEqualTo(PluginBand.Early);
        await Assert.That(new AbbrPlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(new CaretTildePlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(new CheckListPlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(new CriticMarkupPlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(new DefListPlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(new DetailsPlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(new FootnotesPlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(new InlineHilitePlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(new MarkPlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(new MdInHtmlPlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(new TablesPlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(new TabsPlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
    }

    /// <summary>Drives <paramref name="plugin"/> over a tiny fixed source against the supplied <paramref name="sink"/>.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="sink">Output writer.</param>
    private static void RunPreRender(IPagePreRenderPlugin plugin, IBufferWriter<byte> sink)
    {
        PagePreRenderContext ctx = new("p.md", "plain"u8, sink);
        plugin.PreRender(in ctx);
    }
}
