// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Feedback.Tests;

/// <summary>Behavior tests for <c>FeedbackPlugin</c>.</summary>
public class FeedbackPluginTests
{
    /// <summary>Article HTML used as page content.</summary>
    private const string Body = "<p>body</p>";

    /// <summary>Number of static assets the plugin ships.</summary>
    private const int AssetCount = 2;

    /// <summary>Gets the article HTML as UTF-8.</summary>
    private static ReadOnlySpan<byte> BodyBytes => "<p>body</p>"u8;

    /// <summary>The widget is appended after the article HTML with both buttons and the thank-you text.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AppendsWidgetAfterContent()
    {
        var html = Run(new(), "# Hi\n"u8, BodyBytes);
        await Assert.That(html).StartsWith(Body);
        await Assert.That(html).Contains("Was this page helpful?");
        await Assert.That(html).Contains("data-nd-feedback-value=\"1\">Yes</button>");
        await Assert.That(html).Contains("data-nd-feedback-value=\"0\">No</button>");
        await Assert.That(html).Contains("data-thanks=\"Thanks for your feedback!\"");
        await Assert.That(html).DoesNotContain("data-link-template");
    }

    /// <summary>Either supported spelling of false leaves the page unchanged.</summary>
    /// <param name="source">Page source with a negative feedback flag.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("---\nfeedback: false\n---\n# Hi\n")]
    [Arguments("---\nfeedback: False\n---\n# Hi\n")]
    public async Task FrontmatterFalseHidesWidget(string source)
    {
        var html = Run(new(), Encoding.UTF8.GetBytes(source), BodyBytes);
        await Assert.That(html).IsEqualTo(Body);
    }

    /// <summary>Frontmatter <c>feedback: true</c> keeps the widget.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FrontmatterTrueKeepsWidget()
    {
        var html = Run(new(), "---\nfeedback: true\n---\n# Hi\n"u8, BodyBytes);
        await Assert.That(html).Contains("nd-feedback");
    }

    /// <summary>Configured text is escaped and the link template is emitted for the script.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task OptionsAreEscapedAndLinkTemplateEmitted()
    {
        var options = FeedbackOptions.Default with
        {
            ThankYouText = [.. "Thanks \"friend\""u8],
            NotHelpfulLinkTemplate = [.. "https://github.com/o/r/issues/new?title={title}&body={url}"u8],
            Title = [.. "Useful <b>?"u8],
        };
        var html = Run(new(options), default, BodyBytes);
        await Assert.That(html).Contains("data-thanks=\"Thanks &quot;friend&quot;\"");
        await Assert.That(html).Contains("data-link-template=\"https://github.com/o/r/issues/new?title={title}&amp;body={url}\"");
        await Assert.That(html).Contains("Useful &lt;b&gt;?");
    }

    /// <summary>A missing link template does not disable the feedback widget.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRender_NullLinkTemplate_OmitsLinkAttributes()
    {
        var options = FeedbackOptions.Default with { NotHelpfulLinkTemplate = null! };

        var html = Run(new(options), default, BodyBytes);

        await Assert.That(html).Contains("class=\"nd-feedback\"");
        await Assert.That(html).DoesNotContain("data-link-template");
        await Assert.That(html).DoesNotContain("data-link-text");
    }

    /// <summary>The widget is a late post-render step even when no article HTML is present.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PipelineContract_AppendsFeedbackDuringLatePostRendering()
    {
        var plugin = new FeedbackPlugin();

        await Assert.That(plugin.Name.SequenceEqual("feedback"u8)).IsTrue();
        await Assert.That(plugin.PostRenderPriority.Band).IsEqualTo(PluginBand.Late);
        await Assert.That(plugin.NeedsRewrite([])).IsTrue();
    }

    /// <summary>The head extras link the stylesheet and script, and the assets ship with the plugin.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ShipsAssetsAndHeadLinks()
    {
        FeedbackPlugin plugin = new();
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        var head = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(head).Contains("/assets/extensions/feedback.css");
        await Assert.That(head).Contains("/assets/extensions/feedback.js");
        var assets = plugin.StaticAssets;
        await Assert.That(assets.Length).IsEqualTo(AssetCount);
        var script = Encoding.UTF8.GetString(assets[1].Bytes);
        await Assert.That(script).Contains("nstd:page-load");
        await Assert.That(script).Contains("gtag");
        await Assert.That(script).Contains("plausible");
        await Assert.That(script).Contains("umami");
        await Assert.That(script).Contains("fathom");
        await Assert.That(Encoding.UTF8.GetString(assets[0].Bytes)).Contains("--md-sys-color-primary");
    }

    /// <summary>UseFeedback registers the plugin.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task UseFeedbackRegisters()
    {
        await Assert.That(new DocBuilder().UseFeedback()).IsTypeOf<DocBuilder>();
        await Assert.That(new DocBuilder().UseFeedback(FeedbackOptions.Default)).IsTypeOf<DocBuilder>();
    }

    /// <summary>Runs one post-render call and returns the output.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="source">Markdown source.</param>
    /// <param name="html">Article HTML.</param>
    /// <returns>Rewritten HTML.</returns>
    private static string Run(FeedbackPlugin plugin, ReadOnlySpan<byte> source, ReadOnlySpan<byte> html)
    {
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext ctx = new("p.md", source, html, output);
        plugin.PostRender(in ctx);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
