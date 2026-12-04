// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;

namespace NuStreamDocs.ContentLoader.Feed.Tests;

/// <summary>Checks RSS and Atom fields and their mapping to synthetic Markdown pages.</summary>
public class FeedModelFuzzTests
{
    /// <summary>Feed URL used only through the test transport.</summary>
    private const string SourceUrl = "https://feed.example.test/posts.xml";

    /// <summary>Date carried by the generated items.</summary>
    private const string PublicationDate = "2026-11-27T12:00:00Z";

    /// <summary>Structured items preserve document order, alternate links, content priority, and collision-free routes.</summary>
    /// <param name="cancellationToken">Cancellation for generated cases and requests.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task FeedItemsAndPagesMatchTheGeneratedModel(CancellationToken cancellationToken)
    {
        const int MaxTitleWord = 16;
        const int MaxItems = 6;
        const int Samples = 96;
        var labels = Gen.String[Gen.Char['A', 'Z'], 1, MaxTitleWord];
        await Gen.Select(labels, Gen.Int[1, MaxItems], Gen.Bool, Gen.Bool).SampleAsync(
            async (label, count, atom, fullContent) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var title = $"Title {label} & \"Εικ\"";
                var xml = BuildFeed(title, count, atom, fullContent);
                using var transport = new FeedHttpClientFixture(xml, HttpStatusCode.OK);
                FeedContentLoader loader = new(SourceUrl, "notes", () => transport.Client, NullLogger.Instance);
                var pages = await loader.LoadAsync(new(default), cancellationToken);
                var items = RssAtomReader.Read(xml);
                await Assert.That(pages.Length).IsEqualTo(count);
                await Assert.That(items.Length).IsEqualTo(count);

                for (var index = 0; index < count; index++)
                {
                    var (id, link, summary, content) = ItemData(index);
                    var expectedBody = fullContent ? content : summary;
                    var item = items[index];
                    await Assert.That(Encoding.UTF8.GetString(item.Title)).IsEqualTo(title);
                    await Assert.That(Encoding.UTF8.GetString(item.Identifier)).IsEqualTo(id);
                    await Assert.That(Encoding.UTF8.GetString(item.Date)).IsEqualTo(PublicationDate);
                    await Assert.That(Encoding.UTF8.GetString(item.Link)).IsEqualTo(link);
                    await Assert.That(Encoding.UTF8.GetString(item.ContentHtml)).IsEqualTo(expectedBody);

                    var suffix = index == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"-{index + 1}");
                    var route = $"notes/title-{label.ToLowerInvariant()}{suffix}.md";
                    await Assert.That(pages[index].RelativePath.Value).IsEqualTo(route);
                    await Assert.That(Encoding.UTF8.GetString(pages[index].MarkdownBytes))
                        .IsEqualTo($"---\ntitle: \"Title {label} & \\\"Εικ\\\"\"\ndate: \"{PublicationDate}\"\nsource: \"{SourceUrl}\"\nexternal_url: \"{link}\"\n---\n\n{expectedBody}\n");
                }
            },
            iter: Samples);
    }

    /// <summary>Creates feed XML with deliberately ordered competing fields.</summary>
    /// <param name="title">Shared title for the entries.</param>
    /// <param name="count">Number of entries.</param>
    /// <param name="atom">Whether to use Atom instead of RSS.</param>
    /// <param name="fullContent">Whether entries include content separately from their summaries.</param>
    /// <returns>UTF-8 XML.</returns>
    private static byte[] BuildFeed(string title, int count, bool atom, bool fullContent)
    {
        XNamespace ns = atom ? "http://www.w3.org/2005/Atom" : string.Empty;
        XElement container = new(ns + (atom ? "feed" : "channel"));
        for (var index = 0; index < count; index++)
        {
            container.Add(BuildEntry(ns, title, index, atom, fullContent));
        }

        var feed = atom ? container : new XElement("rss", new XAttribute("version", "2.0"), container);
        return Encoding.UTF8.GetBytes(feed.ToString(SaveOptions.DisableFormatting));
    }

    /// <summary>Creates one RSS item or Atom entry with distinct link and content fields.</summary>
    /// <param name="ns">Namespace of the containing document.</param>
    /// <param name="title">Title of the entry.</param>
    /// <param name="index">Index of the entry.</param>
    /// <param name="atom">Whether the containing document is Atom.</param>
    /// <param name="fullContent">Whether to add a separate full-content field.</param>
    /// <returns>The feed entry.</returns>
    private static XElement BuildEntry(XNamespace ns, string title, int index, bool atom, bool fullContent)
    {
        var (id, url, summary, content) = ItemData(index);
        var item = new XElement(
            ns + (atom ? "entry" : "item"),
            new XElement(ns + "title", $"  {title}  "),
            new XElement(ns + (atom ? "updated" : "pubDate"), PublicationDate),
            new XElement(ns + (atom ? "id" : "guid"), id),
            new XElement(ns + (atom ? "summary" : "description"), summary));
        if (atom)
        {
            item.Add(new XElement(ns + "link", new XAttribute("rel", "self"), new XAttribute("href", SourceUrl)));
            item.Add(new XElement(ns + "link", new XAttribute("rel", "alternate"), new XAttribute("href", url)));
        }
        else
        {
            item.Add(new XElement("link", url));
        }

        if (fullContent)
        {
            var contentName = atom ? ns + "content" : XName.Get("encoded", "http://purl.org/rss/1.0/modules/content/");
            item.Add(new XElement(contentName, content));
        }

        return item;
    }

    /// <summary>Provides distinct observable fields for each ordered item.</summary>
    /// <param name="index">Index of the item.</param>
    /// <returns>ID, URL, summary, and full content.</returns>
    private static (string Id, string Link, string Summary, string Content) ItemData(int index)
    {
        var value = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return ($"urn:fixture:{value}", $"https://feed.example.test/{value}?a=1&b=2", $"<p>summary {value}</p>", $"<p>content {value}</p>");
    }
}
