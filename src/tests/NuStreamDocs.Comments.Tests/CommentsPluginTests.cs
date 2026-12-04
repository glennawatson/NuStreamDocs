// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Comments.Tests;

/// <summary>Behavior tests for <c>CommentsPlugin</c>.</summary>
public class CommentsPluginTests
{
    /// <summary>Article HTML used as page content.</summary>
    private const string Body = "<p>body</p>";

    /// <summary>Number of static assets the plugin ships.</summary>
    private const int AssetCount = 2;

    /// <summary>Gets the article HTML as UTF-8.</summary>
    private static ReadOnlySpan<byte> BodyBytes => "<p>body</p>"u8;

    /// <summary>Gets default options for a sample repository.</summary>
    private static CommentsOptions Sample => CommentsOptions.Create("o/r"u8, "R_1"u8, "General"u8, "DIC_1"u8);

    /// <summary>The section carries every giscus attribute with the documented defaults.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmitsGiscusAttributesWithDefaults()
    {
        var html = Run(Sample, default, BodyBytes);
        await Assert.That(html).StartsWith(Body);
        await Assert.That(html).Contains("data-repo=\"o/r\"");
        await Assert.That(html).Contains("data-repo-id=\"R_1\"");
        await Assert.That(html).Contains("data-category=\"General\"");
        await Assert.That(html).Contains("data-category-id=\"DIC_1\"");
        await Assert.That(html).Contains("data-mapping=\"pathname\"");
        await Assert.That(html).Contains("data-strict=\"0\"");
        await Assert.That(html).Contains("data-reactions-enabled=\"1\"");
        await Assert.That(html).Contains("data-input-position=\"bottom\"");
        await Assert.That(html).Contains("data-lang=\"en\"");
        await Assert.That(html).Contains("data-loading=\"lazy\"");
        await Assert.That(html).Contains("data-nd-theme=\"preferred_color_scheme\"");
    }

    /// <summary>Writes the configured matching and reaction flags instead of the defaults.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRender_StrictWithoutReactions_EmitsConfiguredFlags()
    {
        var options = Sample with { Strict = true, ReactionsEnabled = false };
        var html = Run(options, default, BodyBytes);

        await Assert.That(html).Contains("data-strict=\"1\"").And.Contains("data-reactions-enabled=\"0\"");
    }

    /// <summary>Attribute values are escaped.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EscapesValues()
    {
        var options = Sample with { Category = [.. "A \"b\" <c>"u8] };
        var html = Run(options, default, BodyBytes);
        await Assert.That(html).Contains("data-category=\"A &quot;b&quot; &lt;c&gt;\"");
    }

    /// <summary><c>comments: false</c> hides the section even when the site default is on.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FrontmatterFalseHidesComments()
    {
        var html = Run(Sample, "---\ncomments: false\n---\n# Hi\n"u8, BodyBytes);
        await Assert.That(html).IsEqualTo(Body);
    }

    /// <summary>Honors title-cased frontmatter booleans from YAML files.</summary>
    /// <param name="source">A page with an explicit comments setting.</param>
    /// <param name="enabled">Whether the setting shows the comments section.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("---\ncomments: True\n---\n# Hi\n", true)]
    [Arguments("---\ncomments: False\n---\n# Hi\n", false)]
    public async Task PostRender_TitleCasedOverride_HonorsPageChoice(string source, bool enabled)
    {
        var options = Sample with { EnabledByDefault = !enabled };
        var html = Run(options, Encoding.UTF8.GetBytes(source), BodyBytes);

        await Assert.That(html.Contains("data-nd-comments", StringComparison.Ordinal)).IsEqualTo(enabled);
    }

    /// <summary>With the site default off, only <c>comments: true</c> pages get comments.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task OptInModeNeedsFrontmatterTrue()
    {
        var options = Sample with { EnabledByDefault = false };
        await Assert.That(Run(options, "# Hi\n"u8, BodyBytes)).IsEqualTo(Body);
        await Assert.That(Run(options, "---\ncomments: true\n---\n# Hi\n"u8, BodyBytes)).Contains("nd-comments");
    }

    /// <summary>The script loads giscus, handles soft navigation and posts theme changes to the iframe.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ScriptHandlesNavigationAndThemeChanges()
    {
        CommentsPlugin plugin = new(Sample);
        var assets = plugin.StaticAssets;
        await Assert.That(assets.Length).IsEqualTo(AssetCount);
        var script = Encoding.UTF8.GetString(assets[1].Bytes);
        await Assert.That(script).Contains("https://giscus.app\"");
        await Assert.That(script).Contains("/client.js");
        await Assert.That(script).Contains("nstd:page-load");
        await Assert.That(script).Contains("data-md-color-scheme");
        await Assert.That(script).Contains("setConfig");
        await Assert.That(script).Contains("postMessage");
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).Contains("/assets/extensions/comments.js");
    }

    /// <summary>UseGiscus registers the plugin.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task UseGiscusRegisters()
    {
        await Assert.That(new DocBuilder().UseGiscus("o/r"u8, "R_1"u8, "General"u8, "DIC_1"u8)).IsTypeOf<DocBuilder>();
        await Assert.That(new DocBuilder().UseGiscus(Sample)).IsTypeOf<DocBuilder>();
    }

    /// <summary>Identifies the late-stage plugin and accepts pages without an article body.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Metadata_EmptyHtml_StillRunsInLateBand()
    {
        var plugin = new CommentsPlugin(Sample);

        await Assert.That(Encoding.UTF8.GetString(plugin.Name)).IsEqualTo("comments");
        await Assert.That(plugin.PostRenderPriority.Band).IsEqualTo(PluginBand.Late);
        await Assert.That(plugin.NeedsRewrite([])).IsTrue();
    }

    /// <summary>Runs one post-render call and returns the output.</summary>
    /// <param name="options">Plugin options.</param>
    /// <param name="source">Markdown source.</param>
    /// <param name="html">Article HTML.</param>
    /// <returns>Rewritten HTML.</returns>
    private static string Run(CommentsOptions options, ReadOnlySpan<byte> source, ReadOnlySpan<byte> html)
    {
        CommentsPlugin plugin = new(options);
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext ctx = new("p.md", source, html, output);
        plugin.PostRender(in ctx);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
