// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.ExternalLinks.Tests;

/// <summary>Behavior tests for <c>ExternalLinksPlugin</c>.</summary>
public class ExternalLinksPluginTests
{
    /// <summary>Hidden label markup the default options write.</summary>
    private const string DefaultLabel = "<span class=\"nd-external__label\"> (opens in a new tab)</span>";

    /// <summary>A plain external link.</summary>
    private const string SimpleLink = "<a href=\"https://o.example\">x</a>";

    /// <summary>The attribute that opens a link in a new tab.</summary>
    private const string TargetBlank = "target=\"_blank\"";

    /// <summary>Initial output capacity.</summary>
    private const int InitialOutputCapacity = 256;

    /// <summary>Verifies the plugin name is stable.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Name_IsStable() =>
        await Assert.That(new ExternalLinksPlugin().Name.SequenceEqual("external-links"u8)).IsTrue();

    /// <summary>Verifies an external link gets a target, rel, class and hidden label.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExternalLink_GetsTargetRelClassAndLabel()
    {
        var output = await Run(new(), "<p><a href=\"https://other.example/x\">Other</a></p>");
        await Assert.That(output).IsEqualTo(
            $"<p><a href=\"https://other.example/x\" class=\"nd-external\" rel=\"noopener noreferrer\" {TargetBlank}>Other{DefaultLabel}</a></p>");
    }

    /// <summary>Verifies a protocol-relative link is external.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ProtocolRelativeLink_IsExternal()
    {
        var output = await Run(new(), "<a href=\"//cdn.example/x\">x</a>");
        await Assert.That(output).Contains(TargetBlank);
    }

    /// <summary>Verifies relative, anchor, mailto and tel links are untouched.</summary>
    /// <param name="href">The non-external href.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("/guide/")]
    [Arguments("guide.html")]
    [Arguments("#top")]
    [Arguments("mailto:a@b.example")]
    [Arguments("tel:+123")]
    [Arguments("ftp://files.example/x")]
    [Arguments("https://")]
    public async Task NonExternalHref_IsUntouched(string href)
    {
        var html = $"<a href=\"{href}\">x</a>";
        await Assert.That(await Run(new(), html)).IsEqualTo(html);
    }

    /// <summary>Verifies an absolute link to the site's own host is internal, ignoring case, port and user info.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AbsoluteLinkToOwnHost_IsInternal()
    {
        const string Html = "<a href=\"https://Docs.Example:8080/a\">a</a><a href=\"//docs.example/b\">b</a><a href=\"http://me@docs.example/c\">c</a>";
        await Assert.That(await Run(new(), Html, "https://docs.example/site/")).IsEqualTo(Html);
    }

    /// <summary>Verifies extra internal hosts are left alone.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExtraInternalHost_IsInternal()
    {
        var options = ExternalLinksOptions.Default with { InternalHosts = [[.. "other.example"u8], [.. "api.example"u8]] };
        const string Html = "<a href=\"https://api.example/x\">x</a>";
        await Assert.That(await Run(new(options), Html)).IsEqualTo(Html);
    }

    /// <summary>Verifies that an absolute link to another host remains external with a site URL configured.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DifferentSiteHost_IsExternal() =>
        await Assert.That(await Run(new(), SimpleLink, "https://docs.example/")).Contains(TargetBlank);

    /// <summary>Verifies every absolute link is external when no site URL is configured.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NoSiteUrl_TreatsAbsoluteLinksAsExternal() =>
        await Assert.That(await Run(new(), "<a href=\"https://docs.example/x\">x</a>")).Contains(TargetBlank);

    /// <summary>Verifies an existing target other than _blank leaves the link alone.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExistingSelfTarget_LeavesLinkAlone()
    {
        const string Html = "<a href=\"https://o.example\" target=\"_self\">x</a>";
        await Assert.That(await Run(new(), Html)).IsEqualTo(Html);
    }

    /// <summary>Verifies an existing _blank target is kept and not duplicated.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExistingBlankTarget_IsKept()
    {
        var output = await Run(new(), $"<a href=\"https://o.example\" {TargetBlank}>x</a>");
        await Assert.That(output).IsEqualTo(
            $"<a href=\"https://o.example\" {TargetBlank} class=\"nd-external\" rel=\"noopener noreferrer\">x{DefaultLabel}</a>");
    }

    /// <summary>Verifies an existing rel is merged without duplicates.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExistingRel_IsMerged()
    {
        var output = await Run(new(), "<a rel=\"nofollow noopener\" href=\"https://o.example\">x</a>");
        await Assert.That(output).Contains("rel=\"nofollow noopener noreferrer\"");
        await Assert.That(output).DoesNotContain("rel=\"nofollow noopener\" ");
    }

    /// <summary>Verifies an existing class is extended.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExistingClass_IsExtended() =>
        await Assert.That(await Run(new(), "<a class=\"btn\" href=\"https://o.example\">x</a>")).Contains("class=\"btn nd-external\"");

    /// <summary>Verifies that replacing class and rel keeps their original order and neighboring attributes.</summary>
    /// <param name="attrs">The class and rel attributes in their original order.</param>
    /// <param name="expectedAttrs">The updated attributes in the same order.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("class=\"btn\" rel=\"nofollow\"", "class=\"btn nd-external\" rel=\"nofollow noopener noreferrer\"")]
    [Arguments("rel=\"nofollow\" class=\"btn\"", "rel=\"nofollow noopener noreferrer\" class=\"btn nd-external\"")]
    public async Task ExistingClassAndRel_KeepTheirOrder(string attrs, string expectedAttrs)
    {
        var output = await Run(new(), $"<a {attrs} href=\"https://o.example\">x</a>");
        await Assert.That(output).IsEqualTo($"<a {expectedAttrs} href=\"https://o.example\" {TargetBlank}>x{DefaultLabel}</a>");
    }

    /// <summary>Verifies that trailing whitespace in the class value does not exclude an external link.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ClassWithTrailingWhitespace_IsNotSkipped() =>
        await Assert.That(await Run(new(), "<a class=\"btn  \" href=\"https://o.example\">x</a>"))
            .Contains("class=\"btn   nd-external\"");

    /// <summary>Verifies a skip class excludes the link.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SkipClass_ExcludesLink()
    {
        const string Html = "<a class=\"a no-external\" href=\"https://o.example\">x</a>";
        await Assert.That(await Run(new(), Html)).IsEqualTo(Html);
    }

    /// <summary>Verifies links inside pre and code are untouched, while later links are processed.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LinksInPreAndCode_AreUntouched()
    {
        const string Code = "<pre><code><a href=\"https://o.example\">x</a></code></pre><code><a href=\"https://o.example\">y</a></code>";
        var output = await Run(new(), $"{Code}<a href=\"https://o.example\">z</a>");
        await Assert.That(output).StartsWith(Code);
        await Assert.That(output).EndsWith($"z{DefaultLabel}</a>");
    }

    /// <summary>Verifies markup inside script, style and comments is not treated as a link.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ScriptStyleAndComments_AreSkipped()
    {
        const string Html = "<script>var a='<a href=\"https://o.example\">';</script><!-- <a href=\"https://o.example\"> --><style>/*<a href=\"https://o.example\">*/</style>";
        await Assert.That(await Run(new(), Html)).IsEqualTo(Html);
    }

    /// <summary>Verifies that HTML without a complete external anchor stays unchanged.</summary>
    /// <param name="html">HTML with ignored or incomplete markup.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<!doctype html><a title=\"https://o.example\">title only</a>")]
    [Arguments("<a href=\"https://o.example\"")]
    [Arguments("trailing less-than sign <")]
    [Arguments("truncated anchor name <a")]
    [Arguments("<!-- <a href=\"https://o.example\">x</a>")]
    [Arguments("<script>const x = '<a href=\"https://o.example\">';")]
    [Arguments("<script>const x = '<a href=\"https://o.example\">';</")]
    public async Task IgnoredOrIncompleteMarkup_IsUnchanged(string html) =>
        await Assert.That(await Run(new(), html)).IsEqualTo(html);

    /// <summary>Verifies that a link without a closing tag is still marked, but receives no hidden label.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LinkWithoutClosingTag_IsMarkedWithoutLabel() =>
        await Assert.That(await Run(new(), "<a href=\"https://o.example\">"))
            .IsEqualTo($"<a href=\"https://o.example\" class=\"nd-external\" rel=\"noopener noreferrer\" {TargetBlank}>");

    /// <summary>Verifies that a hidden label follows nested markup inside the anchor.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LinkWithNestedMarkup_AddsLabelAfterNestedContent() =>
        await Assert.That(await Run(new(), "<a href=\"https://o.example\"><em>x</em></a>"))
            .EndsWith($"<em>x</em>{DefaultLabel}</a>");

    /// <summary>Verifies the icon option adds the icon class.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IconOption_AddsIconClass() =>
        await Assert.That(await Run(new(ExternalLinksOptions.Default with { AddIcon = true }), SimpleLink))
            .Contains("class=\"nd-external nd-external--icon\"");

    /// <summary>Verifies turning the target off drops the target and the hidden label.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TargetOff_AddsNeitherTargetNorLabel()
    {
        var output = await Run(new(ExternalLinksOptions.Default with { AddTarget = false }), SimpleLink);
        await Assert.That(output).DoesNotContain("target=");
        await Assert.That(output).DoesNotContain("nd-external__label");
        await Assert.That(output).Contains("rel=\"noopener noreferrer\"");
    }

    /// <summary>Verifies an empty label and empty rel add nothing.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmptyLabelAndRel_AddNothing()
    {
        var options = ExternalLinksOptions.Default with { HiddenLabel = [], Rel = [] };
        var output = await Run(new(options), SimpleLink);
        await Assert.That(output).DoesNotContain("rel=");
        await Assert.That(output).DoesNotContain("nd-external__label");
        await Assert.That(output).Contains(TargetBlank);
    }

    /// <summary>Verifies that a missing label does not prevent the link from opening in a new tab.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NullLabel_AddsNoLabel() =>
        await Assert.That(await Run(new(ExternalLinksOptions.Default with { HiddenLabel = null! }), SimpleLink))
            .IsEqualTo($"<a href=\"https://o.example\" class=\"nd-external\" rel=\"noopener noreferrer\" {TargetBlank}>x</a>");

    /// <summary>Verifies the label text is escaped.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HiddenLabel_IsEscaped()
    {
        var options = ExternalLinksOptions.Default with { HiddenLabel = [.. "<new> & tab"u8] };
        await Assert.That(await Run(new(options), SimpleLink)).Contains("&lt;new&gt; &amp; tab");
    }

    /// <summary>Verifies a processed link is not processed twice.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AlreadyProcessedLink_IsNotProcessedAgain()
    {
        var once = await Run(new(), SimpleLink);
        await Assert.That(await Run(new(), once)).IsEqualTo(once);
    }

    /// <summary>Verifies an abbr tag is not mistaken for an anchor and an uppercase anchor is handled.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TagNames_MatchWholeNamesIgnoringCase()
    {
        const string Abbr = "<abbr title=\"https://o.example\">x</abbr>";
        await Assert.That(await Run(new(), Abbr)).IsEqualTo(Abbr);
        await Assert.That(await Run(new(), "<A HREF=\"https://o.example\">x</A>")).Contains("nd-external");
    }

    /// <summary>Verifies pages without an anchor and a URL scheme are skipped.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NeedsRewrite_RequiresAnchorAndScheme()
    {
        ExternalLinksPlugin plugin = new();
        await Assert.That(plugin.NeedsRewrite("<p>https://x.example</p>"u8)).IsFalse();
        await Assert.That(plugin.NeedsRewrite("<a href=\"/x\">x</a>"u8)).IsFalse();
        await Assert.That(plugin.NeedsRewrite("<a href=\"https://x.example\">x</a>"u8)).IsTrue();
        await Assert.That(plugin.NeedsRewrite("<a href=\"//x.example\">x</a>"u8)).IsTrue();
        await Assert.That(plugin.NeedsRewrite("<a href='//x.example'>x</a>"u8)).IsTrue();
    }

    /// <summary>Verifies that links are configured in the normal band and rewritten in the late band.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Priorities_ConfigureNormallyAndRewriteLate()
    {
        var plugin = new ExternalLinksPlugin();
        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.PostRenderPriority).IsEqualTo(new(PluginBand.Late));
    }

    /// <summary>Verifies the head extra links the stylesheet and the plugin ships it.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HeadExtraAndStaticAssets_ShipStylesheet()
    {
        ExternalLinksPlugin plugin = new();
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).Contains("href=\"/assets/stylesheets/nstd-external-links.css\"");
        await Assert.That(plugin.StaticAssets[0].Path.Value).IsEqualTo("assets/stylesheets/nstd-external-links.css");
    }

    /// <summary>Verifies the stylesheet is pruned from a page with no processed link and kept otherwise.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StylesheetPruner_RemovesLinkOnlyWhenUnused()
    {
        ExternalLinksStylesheetPruner pruner = new();
        var unused = "<html><head><link rel=\"stylesheet\" href=\"/assets/stylesheets/nstd-external-links.css\">\n</head><body><p>x</p></body></html>"u8.ToArray();
        var used = "<html><head><link rel=\"stylesheet\" href=\"/assets/stylesheets/nstd-external-links.css\">\n</head><body><a class=\"nd-external\">x</a></body></html>"u8.ToArray();
        await Assert.That(pruner.NeedsRewrite(unused)).IsTrue();
        await Assert.That(pruner.NeedsRewrite(used)).IsFalse();

        ArrayBufferWriter<byte> output = new(InitialOutputCapacity);
        PagePostRenderContext context = new("p.md", default, unused, output);
        IPagePostRenderPlugin postRender = pruner;
        postRender.PostRender(in context);
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).IsEqualTo("<html><head></head><body><p>x</p></body></html>");
    }

    /// <summary>Verifies the pruner's registration name and its use of the shared stylesheet pruning phase.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StylesheetPruner_UsesSharedPruningPriority()
    {
        var pruner = new ExternalLinksStylesheetPruner();
        await Assert.That(pruner.Name.SequenceEqual("external-links-stylesheet"u8)).IsTrue();
        await Assert.That(pruner.PostRenderPriority).IsEqualTo(PageStylesheetPruner.PostRenderPriority);
    }

    /// <summary>Verifies the builder extensions register the plugin.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task UseExternalLinks_Registers()
    {
        await Assert.That(new DocBuilder().UseExternalLinks()).IsTypeOf<DocBuilder>();
        await Assert.That(new DocBuilder().UseExternalLinks(ExternalLinksOptions.Default)).IsTypeOf<DocBuilder>();
    }

    /// <summary>Configures a plugin with an optional site URL and runs one post-render pass.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="html">Input HTML.</param>
    /// <param name="siteUrl">Configured site URL, or an empty string for none.</param>
    /// <returns>The output HTML.</returns>
    private static async Task<string> Run(ExternalLinksPlugin plugin, string html, string siteUrl)
    {
        BuildConfigureContext configure = new("/in", "/out", [], new()) { SiteUrl = Encoding.UTF8.GetBytes(siteUrl) };
        await plugin.ConfigureAsync(configure, CancellationToken.None);
        ArrayBufferWriter<byte> output = new(InitialOutputCapacity);
        var bytes = Encoding.UTF8.GetBytes(html);
        PagePostRenderContext context = new("p.md", default, bytes, output);
        IPagePostRenderPlugin postRender = plugin;
        postRender.PostRender(in context);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }

    /// <summary>Runs one post-render pass with no site URL configured.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="html">Input HTML.</param>
    /// <returns>The output HTML.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<string> Run(ExternalLinksPlugin plugin, string html) => Run(plugin, html, string.Empty);
}
