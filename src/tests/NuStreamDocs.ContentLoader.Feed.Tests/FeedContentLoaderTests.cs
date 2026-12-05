// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;
using NuStreamDocs.ContentLoader.Tests;

namespace NuStreamDocs.ContentLoader.Feed.Tests;

/// <summary>Coverage for <see cref="RssAtomReader"/> and <see cref="FeedContentLoader"/>.</summary>
public class FeedContentLoaderTests
{
    /// <summary>Number of items in the RSS fixture.</summary>
    private const int RssItemCount = 2;

    /// <summary>Routes generated entries below the external content folder.</summary>
    private const string ExternalRoute = "external";

    /// <summary>Gets a two-item RSS 2.0 feed.</summary>
    private static ReadOnlySpan<byte> Rss =>
        """
        <?xml version="1.0"?><rss version="2.0"><channel><title>Blog</title>
        <item><title>First Post</title><link>https://blog.test/first</link>
        <pubDate>Mon, 06 May 2026 12:00:00 GMT</pubDate><guid>https://blog.test/first</guid>
        <description>Summary one</description></item>
        <item><title>Second Post</title><link>https://blog.test/second</link>
        <description>Summary two</description></item></channel></rss>
        """u8;

    /// <summary>Gets a single-entry Atom feed with self and alternate links.</summary>
    private static ReadOnlySpan<byte> Atom =>
        """
        <?xml version="1.0"?><feed xmlns="http://www.w3.org/2005/Atom"><title>Blog</title>
        <entry><title>Atom Entry</title><link rel="self" href="https://a.test/feed"/>
        <link rel="alternate" href="https://a.test/post"/><updated>2026-05-06T12:00:00Z</updated>
        <id>urn:uuid:1</id><content type="html">&lt;p&gt;Body&lt;/p&gt;</content></entry></feed>
        """u8;

    /// <summary>The caller may rotate feed transports between requests, including after an unsuccessful response.</summary>
    /// <param name="cancellationToken">Cancels feed loading and caller-side checks.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedFeedRequestsUseOnlyTheirSuppliedTransport(CancellationToken cancellationToken)
    {
        const int MaximumRequests = 7;
        const int Samples = 32;
        await Gen.Bool.Array[1, MaximumRequests].SampleAsync(
            async responses =>
            {
                using var good = new FeedHttpClientFixture([.. Rss], HttpStatusCode.OK);
                using var absent = new FeedHttpClientFixture([], HttpStatusCode.NotFound);
                var position = 0;
                var endpoint = new Uri("https://feed.example.test/source");
                HttpClient SelectClient()
                {
                    var client = responses[position] ? good.Client : absent.Client;
                    position++;
                    return client;
                }

                var loader = new FeedContentLoader(endpoint.AbsoluteUri, ExternalRoute, SelectClient, NullLogger.Instance);
                foreach (var success in responses)
                {
                    if (success)
                    {
                        var pages = await loader.LoadAsync(new(default), cancellationToken);
                        await Assert.That(pages.Length).IsEqualTo(RssItemCount);
                    }
                    else
                    {
                        await Assert.That(async () => _ = await loader.LoadAsync(new(default), cancellationToken)).Throws<ContentLoaderException>();
                    }
                }

                using var online = await good.Client.GetAsync(endpoint, cancellationToken);
                using var missing = await absent.Client.GetAsync(endpoint, cancellationToken);
                await Assert.That(position).IsEqualTo(responses.Length);
                await Assert.That(online.StatusCode).IsEqualTo(HttpStatusCode.OK);
                await Assert.That(missing.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>The RSS reader extracts each item with its title, link, date, and body.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsRss()
    {
        var items = RssAtomReader.Read([.. Rss]);
        await Assert.That(items.Length).IsEqualTo(RssItemCount);
        await Assert.That(Encoding.UTF8.GetString(items[0].Title)).IsEqualTo("First Post");
        await Assert.That(Encoding.UTF8.GetString(items[0].Link)).IsEqualTo("https://blog.test/first");
        await Assert.That(Encoding.UTF8.GetString(items[0].ContentHtml)).IsEqualTo("Summary one");
    }

    /// <summary>The Atom reader prefers the <c>rel="alternate"</c> link and reads the content element.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsAtomPreferringAlternateLink()
    {
        var items = RssAtomReader.Read([.. Atom]);
        await Assert.That(items.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(items[0].Link)).IsEqualTo("https://a.test/post");
        await Assert.That(Encoding.UTF8.GetString(items[0].ContentHtml)).IsEqualTo("<p>Body</p>");
    }

    /// <summary>Malformed XML and nested markup in a plain-text field are rejected.</summary>
    /// <param name="xml">XML with a syntax or entry-field error.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<not xml")]
    [Arguments("<rss><channel><item><title><i>Invalid title</i></title></item></channel></rss>")]
    public async Task InvalidXmlThrows(string xml) =>
        await Assert.That(() => _ = RssAtomReader.Read(Encoding.UTF8.GetBytes(xml)))
            .Throws<ContentLoaderException>();

    /// <summary>Handles empty items, duplicate fields, link precedence, and embedded XHTML.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Read_OptionalAndRepeatedEntryFields_PreservesTheExpectedValues()
    {
        var xml = """
            <feed xmlns="http://www.w3.org/2005/Atom">
              <entry />
              <entry>
                <link />
                <title />
                <title>First title</title>
                <title>Repeated title</title>
                <link rel="self" href="https://feed.test/self" />
                <link rel="self" href="https://feed.test/other-self" />
                <link rel="alternate" href="https://feed.test/alternate" />
                <link rel="related" href="https://feed.test/related" />
                <extra><content>Ignored nested content</content></extra>
                <content />
                <summary type="xhtml"><div xmlns="http://www.w3.org/1999/xhtml"><p>Markup</p></div></summary>
              </entry>
            </feed>
            """u8;
        var items = RssAtomReader.Read([.. xml]);

        await Assert.That(items).Count().IsEqualTo(RssItemCount);
        await Assert.That(items[0].Title).IsEmpty();
        await Assert.That(items[0].ContentHtml).IsEmpty();
        await Assert.That(Encoding.UTF8.GetString(items[1].Title)).IsEqualTo("First title");
        await Assert.That(Encoding.UTF8.GetString(items[1].Link)).IsEqualTo("https://feed.test/alternate");
        await Assert.That(Encoding.UTF8.GetString(items[1].ContentHtml)).Contains("<p>Markup</p>");
    }

    /// <summary>The loader fetches the feed and produces one page per item with frontmatter and body.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LoaderProducesPages()
    {
        using var fixture = new FeedHttpClientFixture([.. Rss], HttpStatusCode.OK);
        var loader = new FeedContentLoader(
            (UrlPath)"https://blog.test/feed.xml",
            (PathSegment)"blog/external",
            () => fixture.Client,
            NullLogger.Instance);

        var pages = await loader.LoadAsync(new(default), CancellationToken.None);

        await Assert.That(pages.Length).IsEqualTo(RssItemCount);
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("blog/external/first-post.md");
        var md = Encoding.UTF8.GetString(pages[0].MarkdownBytes);
        await Assert.That(md).Contains("title: \"First Post\"");
        await Assert.That(md).Contains("external_url: \"https://blog.test/first\"");
        await Assert.That(md).Contains("Summary one");
    }

    /// <summary>Duplicate slugs get a numeric suffix so routes stay unique.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DuplicateSlugsAreDisambiguated()
    {
        using var fixture = new FeedHttpClientFixture(
            [.. """
                <rss version="2.0"><channel>
                <item><title>Same Title</title><description>a</description></item>
                <item><title>Same Title</title><description>b</description></item></channel></rss>
                """u8],
            HttpStatusCode.OK);
        var loader = new FeedContentLoader(
            (UrlPath)"https://x.test/f",
            (PathSegment)"p",
            () => fixture.Client,
            NullLogger.Instance);

        var pages = await loader.LoadAsync(new(default), CancellationToken.None);

        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("p/same-title.md");
        await Assert.That(pages[1].RelativePath.Value).IsEqualTo("p/same-title-2.md");
    }

    /// <summary>Uses an entry identifier when the title is absent, falling back if no slug can be made.</summary>
    /// <param name="cancellationToken">Token that cancels the load.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LoadAsync_MissingTitles_UsesIdentifierAndFallbackSlug(CancellationToken cancellationToken)
    {
        using var fixture = new FeedHttpClientFixture(
            [.. "<rss><channel><item><guid>Ticket 42!</guid></item><item /></channel></rss>"u8],
            HttpStatusCode.OK);
        var loader = new FeedContentLoader("https://feed.test/rss.xml", ExternalRoute, () => fixture.Client, NullLogger.Instance);

        var pages = await loader.LoadAsync(new(default), cancellationToken);

        await Assert.That(pages).Count().IsEqualTo(RssItemCount);
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("external/ticket-42.md");
        await Assert.That(pages[1].RelativePath.Value).IsEqualTo("external/item.md");
    }

    /// <summary>Escapes quoted scalar content and ensures the document ends in exactly one newline.</summary>
    /// <param name="hasFinalNewline">Whether the supplied body is already line-terminated.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task BuildMarkdown_EscapedScalarAndBody_UsesExactLineEndings(bool hasFinalNewline)
    {
        byte[] body = hasFinalNewline ? [.. "Body\n"u8] : [.. "Body"u8];
        FeedItem item = new([.. "A \"quote\" and \\slash\r\nLine"u8], [], [], [], body);

        var markdown = Encoding.UTF8.GetString(FeedMarkdown.Build(item, []));

        await Assert.That(markdown).IsEqualTo("---\ntitle: \"A \\\"quote\\\" and \\\\slash  Line\"\n---\n\nBody\n");
    }

    /// <summary>Default loaders reuse their transport without carrying response cookies between feeds.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultClientsReuseConnectionsWithoutCookies(CancellationToken cancellationToken)
    {
        const int RequestCount = 2;
        await using var server = new LoopbackFeedServer(RequestCount, [.. Rss]);
        for (var i = 0; i < RequestCount; i++)
        {
            var loader = i is 0
                ? new FeedContentLoader(server.Endpoint, ExternalRoute)
                : new FeedContentLoader(server.Endpoint, ExternalRoute, NullLogger.Instance);
            await Assert.That(loader.Name.SequenceEqual("feed"u8)).IsTrue();
            var pages = await loader.LoadAsync(new(default), cancellationToken);
            await Assert.That(pages[0].RelativePath.Value).IsEqualTo("external/first-post.md");
        }

        var (connections, cookies) = await server.Requests;
        await Assert.That(connections).IsEqualTo(1);
        for (var i = 0; i < cookies.Length; i++)
        {
            await Assert.That(cookies[i]).IsFalse();
        }
    }

    /// <summary>Success and failure preserve factory clients and invoke the factory for each load.</summary>
    /// <param name="fails">Whether the response has an unsuccessful status.</param>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SuppliedClientsRemainCallerOwned(bool fails, CancellationToken cancellationToken)
    {
        const int LoadCount = 2;
        var status = fails ? HttpStatusCode.InternalServerError : HttpStatusCode.OK;
        using var fixture = new FeedHttpClientFixture([.. Rss], status);
        var invocations = 0;
        HttpClient CreateClient()
        {
            invocations++;
            return fixture.Client;
        }

        var endpoint = new Uri("https://factory.test/feed.xml");
        var logger = new FetchFailureLogger();
        var loader = new FeedContentLoader(endpoint.AbsoluteUri, ExternalRoute, CreateClient, logger);
        for (var i = 0; i < LoadCount; i++)
        {
            if (fails)
            {
                var error = await Assert.That(async () => _ = await loader.LoadAsync(new(default), cancellationToken)).Throws<ContentLoaderException>();
                await logger.AssertFailureAsync("feed", endpoint.AbsoluteUri, error);
                continue;
            }

            _ = await loader.LoadAsync(new(default), cancellationToken);
        }

        await Assert.That(invocations).IsEqualTo(LoadCount);
        using var response = await fixture.Client.GetAsync(endpoint, cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(status);
    }
}
