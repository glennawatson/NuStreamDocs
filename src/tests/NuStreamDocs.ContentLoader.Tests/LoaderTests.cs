// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text;
using System.Text.Json;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;

namespace NuStreamDocs.ContentLoader.Tests;

/// <summary>Coverage for the built-in <see cref="IContentLoader"/> implementations.</summary>
public class LoaderTests
{
    /// <summary>Names the header whose scope is restricted to a loader.</summary>
    private const string LoaderHeaderName = "X-Loader";

    /// <summary>Body accepted by both JSON and raw-document transports.</summary>
    private const string RemoteBody = """[{"slug":"remote","body":"remote body"}]""";

    /// <summary>Gets the route shared by file-loader tests.</summary>
    private static ReadOnlySpan<byte> SlugRoute => "p/{slug}.md"u8;

    /// <summary>Gets the configured request header name as UTF-8 bytes.</summary>
    private static ReadOnlySpan<byte> LoaderHeaderBytes => "X-Loader"u8;

    /// <summary>Scoped request headers, method and content survive success or failure without modifying the caller's next request.</summary>
    /// <param name="cancellationToken">Cancels all transport calls.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedHttpRequestsDoNotChangeTheCallersClient(CancellationToken cancellationToken)
    {
        const int Samples = 40;
        const int MaximumLength = 28;
        await Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength], Gen.Bool, Gen.Bool).SampleAsync(
            async (token, post, success) =>
            {
                var status = success ? HttpStatusCode.OK : HttpStatusCode.BadRequest;
                var endpoint = new Uri($"https://fixture.test/{token}");
                var requestBody = post ? Encoding.UTF8.GetBytes($"{{\"id\":\"{token}\"}}") : [];
                Task<byte[]>? content = null;
                using var fixture = new HttpClientFixture(request =>
                {
                    content = request.Content?.ReadAsByteArrayAsync(cancellationToken);
                    return (status, RemoteBody);
                });
                var loader = new HttpContentLoader(
                    endpoint.AbsoluteUri,
                    requestBody,
                    [([.. LoaderHeaderBytes], Encoding.UTF8.GetBytes(token))],
                    ContentMapping.ForRoute(SlugRoute),
                    () => fixture.Client,
                    NullLogger.Instance);
                if (success)
                {
                    var pages = await loader.LoadAsync(new(default), cancellationToken);
                    await Assert.That(pages[0].RelativePath.Value).IsEqualTo("p/remote.md");
                }
                else
                {
                    await Assert.That(async () => _ = await loader.LoadAsync(new(default), cancellationToken)).Throws<ContentLoaderException>();
                }

                var sent = fixture.Handler.Requests[0];
                await Assert.That(sent.Method).IsEqualTo(post ? HttpMethod.Post : HttpMethod.Get);
                string[] sentValues = [.. sent.Headers.GetValues(LoaderHeaderName)];
                await Assert.That(sentValues).HasSingleItem();
                await Assert.That(sentValues[0]).IsEqualTo(token);
                var actual = content is null ? [] : await content;
                await Assert.That(actual.AsSpan().SequenceEqual(requestBody)).IsTrue();
                using var independent = await fixture.Client.GetAsync(endpoint, cancellationToken);
                await Assert.That(independent.StatusCode).IsEqualTo(status);
                await Assert.That(fixture.Handler.Requests[^1].Headers.Contains(LoaderHeaderName)).IsFalse();
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Decoded JSON string and scalar fields produce the same routes, regardless of escape representation.</summary>
    /// <param name="cancellationToken">Cancellation for temporary files and content loading.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task FileLoader_GeneratedJsonScalarsAndBody_UseDecodedValues(CancellationToken cancellationToken)
    {
        const int Samples = 64;
        const string Fixture = "catalog.json";
        var words = Gen.String[Gen.Char['a', 'z'], 1, 16];
        var root = new DirectoryPath(Path.Combine(Path.GetTempPath(), $"nd-content-model-{Guid.NewGuid():N}")).Create();
        try
        {
            await Gen.Select(words, Gen.Int[1, 1000], Gen.Bool, Gen.Bool).SampleAsync(
                async (word, index, active, nested) =>
                {
                    var slug = $"café-{word}";
                    var body = $"# {word}\n\nCrème brûlée \"{word}\".";
                    var literal = active ? "true" : "false";
                    var escapedSlug = JsonEncodedText.Encode(slug);
                    var escapedBody = JsonEncodedText.Encode(body);
                    var entries = FormattableString.Invariant($$"""[{"slug":"{{escapedSlug}}","index":{{index}},"active":{{literal}},"body":"{{escapedBody}}"},{"body":"skip"},0]""");
                    var json = nested ? $$$"""{"data":{"entries":{{{entries}}}}}""" : entries;
                    await root.File(Fixture).WriteAllBytesAsync(Encoding.UTF8.GetBytes(json), cancellationToken);

                    var mapping = ContentMapping.ForRoute("p/{slug}-{index}-{active}/{slug}.md"u8)
                        .WithBodyKey("body"u8).WithFrontmatterKeys([[.. "active"u8]]);
                    mapping = nested ? mapping.WithCollectionPointer("data.entries"u8) : mapping;
                    var pages = await new FileContentLoader(new(Fixture), mapping).LoadAsync(new(root), cancellationToken);
                    await Assert.That(pages).HasSingleItem();
                    await Assert.That(pages[0].RelativePath.Value).IsEqualTo($"p/{slug}-{index}-{literal}/{slug}.md");
                    await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).IsEqualTo($"---\nactive: {literal}\n---\n\n{body}\n");
                },
                iter: Samples,
                threads: 1);
        }
        finally
        {
            root.DeleteRecursive(true);
        }
    }

    /// <summary>Raw document loading retains input order, assigned routes, and exact remote Markdown bytes.</summary>
    /// <param name="cancellationToken">Cancellation for the in-process HTTP transport.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task RawDocumentLoader_GeneratedRemotePages_PreservesRoutesAndOrder(CancellationToken cancellationToken)
    {
        const int Samples = 48;
        var words = Gen.String[Gen.Char['a', 'z'], 1, 16];
        await Gen.Select(words, Gen.Bool).SampleAsync(
            async (word, reversed) =>
            {
                var first = new RawDocumentEntry((UrlPath)$"https://content.example.test/{word}/a.md", new($"a/{word}.md"));
                var second = new RawDocumentEntry((UrlPath)$"https://content.example.test/{word}/z.md", new($"z/{word}.md"));
                RawDocumentEntry[] entries = reversed ? [second, first] : [first, second];
                static string Markdown(Uri url) => $"# Café {url.AbsolutePath}\n\nA source line.\r\n";
                using var fixture = new HttpClientFixture(static request => (HttpStatusCode.OK, Markdown(request.RequestUri!)));
                var loader = new RawDocumentContentLoader(entries, [], () => fixture.Client, NullLogger.Instance);

                var pages = await loader.LoadAsync(new(default), cancellationToken);

                await Assert.That(pages.Length).IsEqualTo(entries.Length);
                for (var i = 0; i < entries.Length; i++)
                {
                    await Assert.That(pages[i].RelativePath).IsEqualTo(entries[i].RoutePath);
                    await Assert.That(Encoding.UTF8.GetString(pages[i].MarkdownBytes)).IsEqualTo(Markdown(new(entries[i].Url.Value)));
                }
            },
            iter: Samples);
    }

    /// <summary>The file loader reads a JSON array and produces pages.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FileLoaderReadsJson()
    {
        var dir = Directory.CreateTempSubdirectory("nstd-cl-");
        try
        {
            var path = Path.Combine(dir.FullName, "data.json");
            await File.WriteAllTextAsync(path, "[{\"slug\":\"a\",\"title\":\"A\",\"body\":\"Hi A\"}]");
            var loader =
                new FileContentLoader(new(path), ContentMapping.ForRoute(SlugRoute).WithBodyKey("body"u8));

            var pages = await loader.LoadAsync(new(default), CancellationToken.None);

            await Assert.That(pages.Length).IsEqualTo(1);
            await Assert.That(pages[0].RelativePath.Value).IsEqualTo("p/a.md");
            await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).Contains("Hi A");
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>The file loader reads both YAML extensions from rooted or root-relative paths.</summary>
    /// <param name="relative">Whether the filename is relative to the build input.</param>
    /// <param name="cancellationToken">Token that cancels the file write and load.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FileLoaderReadsYaml(bool relative, CancellationToken cancellationToken)
    {
        var dir = Directory.CreateTempSubdirectory("nstd-cl-");
        try
        {
            var fileName = relative ? "data.YmL" : "data.yaml";
            var path = Path.Combine(dir.FullName, fileName);
            await File.WriteAllTextAsync(path, "posts:\n  - slug: b\n    title: B\n", cancellationToken);
            var loader = new FileContentLoader(
                new(relative ? fileName : path),
                ContentMapping.ForRoute(SlugRoute).WithCollectionPointer("posts"u8));

            var pages = await loader.LoadAsync(new(dir.FullName), cancellationToken);

            await Assert.That(pages.Length).IsEqualTo(1);
            await Assert.That(pages[0].RelativePath.Value).IsEqualTo("p/b.md");
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>The file loader throws for a missing source with or without a rooted path.</summary>
    /// <param name="rooted">Whether the missing path is absolute.</param>
    /// <param name="cancellationToken">Token that cancels the load.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FileLoaderThrowsWhenMissing(bool rooted, CancellationToken cancellationToken)
    {
        var fileName = $"nstd-missing-{Guid.NewGuid():N}.json";
        var path = rooted ? Path.Combine(Path.GetTempPath(), fileName) : fileName;
        var loader = new FileContentLoader(new(path), ContentMapping.ForRoute(SlugRoute));
        await Assert.That(async () => _ = await loader.LoadAsync(new(default), cancellationToken))
            .Throws<ContentLoaderException>();
    }

    /// <summary>A default error has no underlying exception when no cause is supplied.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ContentLoaderException_DefaultConstructor_HasNoInnerException() =>
        await Assert.That(new ContentLoaderException().InnerException).IsNull();

    /// <summary>The HTTP loader GETs a JSON endpoint and maps the response.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HttpLoaderMapsGetResponse()
    {
        const string Json = "{\"results\":[{\"id\":\"one\",\"title\":\"One\",\"body\":\"Body one\"}]}";
        var loader = new HttpContentLoader(
            (UrlPath)"https://api.example.test/things",
            [],
            [],
            ContentMapping.ForRoute("api/{id}.md"u8).WithBodyKey("body"u8).WithCollectionPointer("results"u8),
            static () => StubHttpHandler.ClientReturning(Json),
            NullLogger.Instance);

        var pages = await loader.LoadAsync(new(default), CancellationToken.None);

        await Assert.That(pages.Length).IsEqualTo(1);
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("api/one.md");
        await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).Contains("Body one");
    }

    /// <summary>The HTTP loader POSTs a request body when one is supplied (GraphQL).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HttpLoaderPostsWhenBodyGiven()
    {
        StubHttpHandler handler = new(static _ => (HttpStatusCode.OK, "{\"data\":{\"nodes\":[{\"id\":\"q\"}]}}"));
        var loader = new HttpContentLoader(
            (UrlPath)"https://gql.example.test/graphql",
            [.. "{\"query\":\"{ nodes { id } }\"}"u8],
            [],
            ContentMapping.ForRoute("g/{id}.md"u8).WithCollectionPointer("data.nodes"u8),
            () => new(handler),
            NullLogger.Instance);

        var pages = await loader.LoadAsync(new(default), CancellationToken.None);

        await Assert.That(pages.Length).IsEqualTo(1);
        await Assert.That(handler.Requests[0].Method).IsEqualTo(HttpMethod.Post);
    }

    /// <summary>The HTTP loader wraps transport failures in a <see cref="ContentLoaderException"/>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HttpLoaderWrapsFailures()
    {
        const string Endpoint = "https://api.example.test/things";
        var logger = new FetchFailureLogger();
        var loader = new HttpContentLoader(
            (UrlPath)Endpoint,
            [],
            [],
            ContentMapping.ForRoute("api/{id}.md"u8),
            static () => new(new StubHttpHandler(static _ => (HttpStatusCode.InternalServerError, "boom"))),
            logger);

        var error = await Assert.That(async () => _ = await loader.LoadAsync(new(default), CancellationToken.None))
            .Throws<ContentLoaderException>();
        await logger.AssertFailureAsync("http", Endpoint, error);
    }

    /// <summary>The raw-document loader passes each fetched body through verbatim at its route.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RawDocumentLoaderPassesThrough()
    {
        const string Markdown = "---\ntitle: Remote\n---\n\n# Remote page\n";
        var loader = new RawDocumentContentLoader(
            [new((UrlPath)"https://raw.example.test/guide.md", new("guide/remote.md"))],
            [],
            static () => StubHttpHandler.ClientReturning(Markdown),
            NullLogger.Instance);

        var pages = await loader.LoadAsync(new(default), CancellationToken.None);

        await Assert.That(pages.Length).IsEqualTo(1);
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("guide/remote.md");
        await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).IsEqualTo(Markdown);
    }

    /// <summary>A raw-document loader with no entries does not need any HTTP requests.</summary>
    /// <param name="cancellationToken">Token that cancels the load.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RawDocumentLoader_EmptyEntries_ReturnsNoPages(CancellationToken cancellationToken)
    {
        var loader = new RawDocumentContentLoader([]);
        var pages = await loader.LoadAsync(new(default), cancellationToken);

        await Assert.That(loader.Name.SequenceEqual("raw-document"u8)).IsTrue();
        await Assert.That(pages).IsEmpty();
    }

    /// <summary>Default transports remain usable across repeated loads.</summary>
    /// <param name="rawDocument">True to load raw Markdown; false to map JSON.</param>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DefaultClientSupportsRepeatedLoads(bool rawDocument, CancellationToken cancellationToken)
    {
        const int LoadCount = 2;
        await using var server = new LoopbackHttpServer(LoadCount, RemoteBody);
        var loader = CreateHttpLoader(rawDocument, server.Endpoint, [], null);

        for (var i = 0; i < LoadCount; i++)
        {
            var pages = await loader.LoadAsync(new(default), cancellationToken);
            await Assert.That(pages.Length).IsEqualTo(1);
            await Assert.That(pages[0].RelativePath.Value).IsEqualTo("remote.md");
            await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).Contains("remote body");
        }

        await Assert.That((await server.Requests).Length).IsEqualTo(LoadCount);
    }

    /// <summary>Default transports isolate configured headers and ignore response cookies.</summary>
    /// <param name="rawDocument">True to load raw Markdown; false to map JSON.</param>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DefaultClientKeepsHeadersAndCookiesIsolated(bool rawDocument, CancellationToken cancellationToken)
    {
        const int RequestCount = 3;
        await using var server = new LoopbackHttpServer(RequestCount, RemoteBody);
        var first = CreateHttpLoader(rawDocument, server.Endpoint, [([.. LoaderHeaderBytes], [.. "first"u8])], null);
        var second = CreateHttpLoader(rawDocument, server.Endpoint, [([.. LoaderHeaderBytes], [.. "second"u8])], null);
        var plain = CreateHttpLoader(rawDocument, server.Endpoint, [], null);

        _ = await first.LoadAsync(new(default), cancellationToken);
        _ = await second.LoadAsync(new(default), cancellationToken);
        _ = await plain.LoadAsync(new(default), cancellationToken);

        var requests = await server.Requests;
        await Assert.That(requests[0][LoaderHeaderName]).IsEqualTo("first");
        await Assert.That(requests[1][LoaderHeaderName]).IsEqualTo("second");
        await Assert.That(requests[^1].ContainsKey(LoaderHeaderName)).IsFalse();
        for (var i = 0; i < requests.Length; i++)
        {
            await Assert.That(requests[i].ContainsKey("Cookie")).IsFalse();
        }
    }

    /// <summary>Loader success and failure leave supplied clients usable without changing their default headers.</summary>
    /// <param name="rawDocument">True to load raw Markdown; false to map JSON.</param>
    /// <param name="fails">True to return an unsuccessful status from the transport.</param>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the test.</returns>
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task SuppliedClientRemainsCallerOwned(bool rawDocument, bool fails, CancellationToken cancellationToken)
    {
        var status = fails ? HttpStatusCode.InternalServerError : HttpStatusCode.OK;
        using var fixture = new HttpClientFixture(status, RemoteBody);
        var handler = fixture.Handler;
        var client = fixture.Client;
        client.DefaultRequestHeaders.Add("X-Caller", "caller");
        var endpoint = new Uri("https://transport.example.test/content");
        using var initialResponse = await client.GetAsync(endpoint, cancellationToken);
        await Assert.That(initialResponse.StatusCode).IsEqualTo(status);
        var loader = CreateHttpLoader(rawDocument, endpoint.AbsoluteUri, [([.. LoaderHeaderBytes], [.. "scoped"u8])], () => client);

        if (fails)
        {
            await Assert.That(async () => _ = await loader.LoadAsync(new(default), cancellationToken)).Throws<ContentLoaderException>();
        }
        else
        {
            _ = await loader.LoadAsync(new(default), cancellationToken);
            _ = await loader.LoadAsync(new(default), cancellationToken);
        }

        await Assert.That(handler.Requests[1].Headers.Contains(LoaderHeaderName)).IsTrue();
        await Assert.That(client.DefaultRequestHeaders.Contains(LoaderHeaderName)).IsFalse();
        using var response = await client.GetAsync(endpoint, cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(status);
        await Assert.That(handler.Requests[^1].Headers.Contains(LoaderHeaderName)).IsFalse();
        await Assert.That(handler.Requests[^1].Headers.Contains("X-Caller")).IsTrue();
    }

    /// <summary>Builds either HTTP-backed loader with the selected transport.</summary>
    /// <param name="rawDocument">True to load raw Markdown; false to map JSON.</param>
    /// <param name="endpoint">Response endpoint.</param>
    /// <param name="headers">Headers scoped to the loader.</param>
    /// <param name="clientFactory">Optional factory for a caller-owned client.</param>
    /// <returns>The configured loader.</returns>
    private static IContentLoader CreateHttpLoader(
        bool rawDocument,
        UrlPath endpoint,
        (byte[] Name, byte[] Value)[] headers,
        Func<HttpClient>? clientFactory)
    {
        if (rawDocument)
        {
            RawDocumentEntry[] entries = [new(endpoint, new("remote.md"))];
            return clientFactory is null
                ? new RawDocumentContentLoader(entries, headers, NullLogger.Instance)
                : new RawDocumentContentLoader(entries, headers, clientFactory, NullLogger.Instance);
        }

        var mapping = ContentMapping.ForRoute("{slug}.md"u8).WithBodyKey("body"u8);
        if (clientFactory is not null)
        {
            return new HttpContentLoader(endpoint, [], headers, mapping, clientFactory, NullLogger.Instance);
        }

        return headers.Length is 0
            ? new HttpContentLoader(endpoint, mapping)
            : new HttpContentLoader(endpoint, [], headers, mapping, NullLogger.Instance);
    }
}
