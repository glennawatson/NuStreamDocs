// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Tests;

/// <summary>Tests for <see cref="PageStylesheetPruner"/>.</summary>
public class PageStylesheetPrunerTests
{
    /// <summary>Gets the path the tab plugin's link ends with.</summary>
    private static ReadOnlySpan<byte> TabsPath => "assets/extensions/tabs.css"u8;

    /// <summary>Gets the markup a tab group writes.</summary>
    private static ReadOnlySpan<byte> TabsMarker => "tabbed-set"u8;

    /// <summary>Stylesheet pruning runs after the theme creates the link.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PruningRunsAfterTheTheme()
    {
        PluginPriority themePriority = new(PluginBand.Latest);
        await Assert.That(PageStylesheetPruner.PostRenderPriority > themePriority).IsTrue();
    }

    /// <summary>A link is unused when the body has no marker, whatever the href prefix.</summary>
    /// <param name="link">Link element as the theme writes it.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<link rel=\"stylesheet\" href=\"/assets/extensions/tabs.css\">")]
    [Arguments("<link rel=\"stylesheet\" href=\"../../assets/extensions/tabs.css\">")]
    [Arguments("<LINK rel=\"stylesheet\" href='assets/extensions/tabs.css'>")]
    public async Task LinkIsUnusedWithoutMarker(string link)
    {
        var unused = IsUnused($"<html><head>{link}</head><body><p>plain</p></body></html>");
        await Assert.That(unused).IsTrue();
    }

    /// <summary>A body that uses the markup keeps the link.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LinkIsUsedWithMarker()
    {
        var unused = IsUnused("<html><head><link rel=\"stylesheet\" href=\"/assets/extensions/tabs.css\"></head><body><div class=\"tabbed-set\"></div></body></html>");
        await Assert.That(unused).IsFalse();
    }

    /// <summary>A page without the link, a longer file name sharing the suffix, a non-link element, or no body is left alone.</summary>
    /// <param name="html">Page HTML.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<html><head></head><body><p>x</p></body></html>")]
    [Arguments("<html><head><link rel=\"stylesheet\" href=\"/assets/extensions/tabs.css.map\"></head><body></body></html>")]
    [Arguments("<html><head><script src=\"/assets/extensions/tabs.css\"></script></head><body></body></html>")]
    [Arguments("<link rel=\"stylesheet\" href=\"/assets/extensions/tabs.css\"><p>fragment</p>")]
    public async Task NothingToRemove(string html)
    {
        var unused = IsUnused(html);
        await Assert.That(unused).IsFalse();
    }

    /// <summary>The link and its trailing newline are removed and everything else is kept.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RemovesOnlyTheLink()
    {
        var output = new ArrayBufferWriter<byte>();
        PageStylesheetPruner.WriteWithoutLink(
            "<html><head><link rel=\"stylesheet\" href=\"a.css\">\n<link rel=\"stylesheet\" href=\"/assets/extensions/tabs.css\">\n<title>T</title></head><body><p>x</p></body></html>"u8,
            TabsPath,
            output);

        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan))
            .IsEqualTo("<html><head><link rel=\"stylesheet\" href=\"a.css\">\n<title>T</title></head><body><p>x</p></body></html>");
    }

    /// <summary>Matching asset text in a non-href attribute cannot remove an unrelated link.</summary>
    /// <param name="attribute">Non-href attribute holding the target path.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("data-href")]
    [Arguments("data-source")]
    [Arguments("type")]
    [Arguments("x")]
    public async Task AssetPathInAnotherAttributeIsNotAnUnusedStylesheet(string attribute)
    {
        var html = $"<head><link href=\"/base.css\" {attribute}=\"/assets/extensions/tabs.css\"></head><body></body>";
        var output = new ArrayBufferWriter<byte>();
        PageStylesheetPruner.WriteWithoutLink(Encoding.UTF8.GetBytes(html), TabsPath, output);

        await Assert.That(IsUnused(html)).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).IsEqualTo(html);
    }

    /// <summary>An empty asset path cannot choose a link to remove.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task EmptyAssetPathLeavesThePageUntouched()
    {
        var source = "<link href=\"base.css\"><body>text</body>"u8;
        ArrayBufferWriter<byte> output = new();
        var unused = PageStylesheetPruner.IsUnused(source, [], TabsMarker);
        PageStylesheetPruner.WriteWithoutLink(source, [], output);
        var unchanged = output.WrittenSpan.SequenceEqual(source);

        await Assert.That(unused).IsFalse();
        await Assert.That(unchanged).IsTrue();
    }

    /// <summary>Only a complete link at a tag boundary qualifies for pruning.</summary>
    /// <param name="head">Head fragment before the body opener.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("assets/extensions/tabs.css\"")]
    [Arguments("<link href=\"assets/extensions/tabs.css")]
    [Arguments("<link href=\"assets/extensions/tabs.css\"")]
    [Arguments("<link href=\"assets/extensions/tabs.css\" title='unterminated")]
    [Arguments("<link href=\"assets/extensions/tabs.css\" but not closed")]
    [Arguments("<link href \"assets/extensions/tabs.css\">")]
    [Arguments("<link-like href=\"assets/extensions/tabs.css\">")]
    [Arguments("<link href=\"base.css\" title='example href=\"assets/extensions/tabs.css\"'>")]
    public async Task MalformedAndUnrelatedLinksDoNotMatch(string head) =>
        await Assert.That(IsUnused($"{head}<body>body</body>")).IsFalse();

    /// <summary>The complete link is removed, including quoted greater-than signs before its closing angle.</summary>
    /// <param name="title">Quote-delimited title containing a greater-than sign.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("title=\"a > b\"")]
    [Arguments("title='a > b'")]
    public async Task RemovesWholeLinkBeforeTheBody(string title)
    {
        const string Body = "<body>text</body>";
        var html = $"<LINK HREF = '/assets/extensions/tabs.css' {title}>{Body}";
        ArrayBufferWriter<byte> output = new();
        PageStylesheetPruner.WriteWithoutLink(Encoding.UTF8.GetBytes(html), TabsPath, output);
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).IsEqualTo(Body);
    }

    /// <summary>A caller can remove a link from a head-only fragment without changing other markup.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RemovesLinkFromHeadFragmentWithoutBody()
    {
        ArrayBufferWriter<byte> output = new();
        PageStylesheetPruner.WriteWithoutLink("<link href=\"/assets/extensions/tabs.css\"><title>Keep</title>"u8, TabsPath, output);
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).IsEqualTo("<title>Keep</title>");
    }

    /// <summary>Checks <paramref name="html"/> against the tab plugin's path and marker.</summary>
    /// <param name="html">Page HTML.</param>
    /// <returns>True when the tab stylesheet link is unused.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsUnused(string html) =>
        PageStylesheetPruner.IsUnused(Encoding.UTF8.GetBytes(html), TabsPath, TabsMarker);
}
