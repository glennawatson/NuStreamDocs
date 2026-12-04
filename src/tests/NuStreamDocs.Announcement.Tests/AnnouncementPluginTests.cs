// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Announcement.Tests;

/// <summary>Behavior tests for <see cref="AnnouncementPlugin"/>.</summary>
public class AnnouncementPluginTests
{
    /// <summary>Site-wide bar text used by the override tests.</summary>
    private const string SiteText = "Site wide";

    /// <summary>Page source with no banner override.</summary>
    private const string PlainSource = "# Title";

    /// <summary>A themed page with a stylesheet link in the head and attributes on the body tag.</summary>
    private const string Page =
        "<html><head><link rel=\"stylesheet\" href=\"/assets/extensions/announcement.css\"></head>"
        + "<body class=\"a>b\" dir=\"ltr\"><header>Top</header></body></html>";

    /// <summary>The site bar goes right after the opening body tag, even when an attribute value holds a <c>&gt;</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SiteBarFollowsTheBodyOpenTag()
    {
        var html = Run(Site("v1", "Hello [docs](/a/)", true), PlainSource, Page);

        await Assert.That(html).Contains("<body class=\"a>b\" dir=\"ltr\">\n<div class=\"nd-announce\"");
        await Assert.That(html).Contains("<a href=\"/a/\">docs</a>");
        await Assert.That(html).Contains("role=\"region\" aria-label=\"Announcement\"");
        await Assert.That(html).Contains("</script>\n<header>Top</header>");
        await Assert.That(html).Contains("href=\"/assets/extensions/announcement.css\"");
    }

    /// <summary>A dismissible bar has a labelled button and an inline script keyed by the id.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DismissibleBarHasButtonAndScript()
    {
        var html = Run(Site("v1", "Hi", true), string.Empty, Page);

        await Assert.That(html).Contains("<button type=\"button\" class=\"nd-announce__close\" aria-label=\"Dismiss announcement\">");
        await Assert.That(html).Contains("k=\"nd-announce:v1\"");
        await Assert.That(html).Contains("localStorage.setItem(k,\"1\")");
        await Assert.That(html).Contains("b.hidden=true");
    }

    /// <summary>A bar that cannot be dismissed has no button and no script.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NonDismissibleBarHasNoButtonOrScript()
    {
        var html = Run(Site(string.Empty, "Hi", false), string.Empty, Page);

        await Assert.That(html).Contains("class=\"nd-announce\"");
        await Assert.That(html).DoesNotContain("<button");
        await Assert.That(html).DoesNotContain("<script");
    }

    /// <summary>Characters that could break out of the script string are escaped in the id.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IdIsEscapedForTheScript()
    {
        var html = Run(Site("a\"</script>'\\&\n\u007f\u00e9", "Hi", true), string.Empty, Page);

        await Assert.That(html).Contains("nd-announce:a\\u0022\\u003c/script\\u003e\\u0027\\u005c\\u0026\\u000a\\u007f\u00e9\"");
        await Assert.That(html).DoesNotContain("a\"</script>");
    }

    /// <summary>A <c>banner:</c> value replaces the site bar and is never dismissible.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FrontmatterBannerReplacesTheSiteBar()
    {
        var html = Run(Site("v1", SiteText, true), "---\ntitle: T\nbanner: 'Beta *docs*'\n---\nBody", Page);

        await Assert.That(html).Contains("Beta <em>docs</em>");
        await Assert.That(html).DoesNotContain(SiteText);
        await Assert.That(html).DoesNotContain("<button");
        await Assert.That(html).DoesNotContain("localStorage");
    }

    /// <summary>A page banner works when the site has no bar of its own.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FrontmatterBannerWorksWithoutASiteBar()
    {
        var html = Run(AnnouncementOptions.PageOnly, "---\nbanner: Heads up\n---\nBody", Page);

        await Assert.That(html).Contains("Heads up");
        await Assert.That(html).Contains("class=\"nd-announce\"");
    }

    /// <summary><c>banner: false</c> hides the site bar and removes the stylesheet link.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BannerFalseHidesTheBarAndPrunesTheLink()
    {
        var html = Run(Site("v1", SiteText, true), "---\nbanner: false\n---\nBody", Page);

        await Assert.That(html).DoesNotContain("nd-announce");
        await Assert.That(html).Contains("<body class=\"a>b\" dir=\"ltr\"><header>");
    }

    /// <summary>With no site bar and no page banner the page loses the unused stylesheet link and is otherwise unchanged.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoBarPrunesTheLink()
    {
        var html = Run(AnnouncementOptions.PageOnly, PlainSource, Page);

        await Assert.That(html).DoesNotContain("announcement.css");
        await Assert.That(html).Contains("<head></head><body");
    }

    /// <summary>A document with no body tag passes through untouched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PageWithoutBodyIsUntouched()
    {
        const string Fragment = "<p>just a fragment</p>";
        var plugin = new AnnouncementPlugin(Site("v1", "Hi", true));

        await Assert.That(plugin.NeedsRewrite("<p>just a fragment</p>"u8)).IsFalse();
        await Assert.That(Run(Site("v1", "Hi", true), string.Empty, Fragment)).IsEqualTo(Fragment);
    }

    /// <summary>A dismissible site bar without an id is rejected.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DismissibleBarWithoutIdThrows() =>
        await Assert.That(static () => new AnnouncementPlugin(Site(string.Empty, "Hi", true))).Throws<ArgumentException>();

    /// <summary>Rejects a missing option object before reading its values.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Constructor_NullOptions_Throws() =>
        await Assert.That(static () => new AnnouncementPlugin(null!)).Throws<ArgumentNullException>();

    /// <summary>Rejects a null dismissal id from callers that do not check nullability.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Constructor_DismissibleBarWithNullId_Throws() =>
        await Assert.That(static () => new AnnouncementPlugin(new(null!, "Notice"u8.ToArray(), true))).Throws<ArgumentException>();

    /// <summary>Treats omitted content like an empty site-wide bar.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRender_NullSiteContent_PrunesUnusedStylesheet()
    {
        var html = Run(new([], null!, true), PlainSource, Page);

        await Assert.That(html).DoesNotContain("announcement.css");
        await Assert.That(html).DoesNotContain("nd-announce");
    }

    /// <summary>Schedules the bar in the latest band after theme rendering.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRenderPriority_AnnouncementPlugin_RunsInLatestBand()
    {
        const int AnnouncementPriority = 20;
        var plugin = new AnnouncementPlugin();

        await Assert.That(plugin.PostRenderPriority).IsEqualTo(new(PluginBand.Latest, AnnouncementPriority));
        await Assert.That(Encoding.UTF8.GetString(plugin.Name)).IsEqualTo("announcement");
    }

    /// <summary>Routes a full themed document to the post-render pass.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NeedsRewrite_ThemedPageWithBody_ReturnsTrue()
    {
        var plugin = new AnnouncementPlugin();
        await Assert.That(plugin.NeedsRewrite("<html><body>Page</body></html>"u8)).IsTrue();
        await Assert.That(plugin.NeedsRewrite("<HTML><BODY>Page</BODY></HTML>"u8)).IsTrue();
    }

    /// <summary>The plugin contributes its stylesheet and head link.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ContributesStylesheetAndLink()
    {
        var plugin = new AnnouncementPlugin();
        ArrayBufferWriter<byte> head = new();
        plugin.WriteHeadExtra(head);

        await Assert.That(plugin.StaticAssets).HasSingleItem();
        await Assert.That(plugin.StaticAssets[0].Path.Value).IsEqualTo("assets/extensions/announcement.css");
        await Assert.That(Encoding.UTF8.GetString(plugin.StaticAssets[0].Bytes)).Contains("--md-sys-color-primary-container");
        await Assert.That(Encoding.UTF8.GetString(head.WrittenSpan)).Contains("/assets/extensions/announcement.css");
    }

    /// <summary>Builds site-wide options from text.</summary>
    /// <param name="id">Dismissal id.</param>
    /// <param name="content">Inline Markdown.</param>
    /// <param name="dismissible">Whether the bar can be dismissed.</param>
    /// <returns>The options.</returns>
    private static AnnouncementOptions Site(string id, string content, bool dismissible) =>
        new(Encoding.UTF8.GetBytes(id), Encoding.UTF8.GetBytes(content), dismissible);

    /// <summary>Runs one post-render pass.</summary>
    /// <param name="options">Plugin options.</param>
    /// <param name="source">Page Markdown source.</param>
    /// <param name="html">Themed page HTML.</param>
    /// <returns>The rewritten HTML.</returns>
    private static string Run(AnnouncementOptions options, string source, string html)
    {
        var plugin = new AnnouncementPlugin(options);
        var sourceBytes = Encoding.UTF8.GetBytes(source);
        var htmlBytes = Encoding.UTF8.GetBytes(html);
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext context = new("page.md", sourceBytes, htmlBytes, output);
        plugin.PostRender(in context);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
