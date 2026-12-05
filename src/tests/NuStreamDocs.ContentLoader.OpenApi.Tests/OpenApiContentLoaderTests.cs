// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.ContentLoader.Tests;

namespace NuStreamDocs.ContentLoader.OpenApi.Tests;

/// <summary>Coverage for <see cref="OpenApiContentLoader"/> and <see cref="OpenApiPageBuilder"/>.</summary>
public class OpenApiContentLoaderTests
{
    /// <summary>A two-operation spec under one tag.</summary>
    private const string Spec = """
        {
          "openapi": "3.0.0",
          "info": { "title": "Demo" },
          "paths": {
            "/users/{id}": {
              "get": {
                "tags": ["Users"],
                "summary": "Get a user",
                "parameters": [
                  { "name": "id", "in": "path", "required": true, "schema": { "type": "string" }, "description": "User id" }
                ],
                "responses": { "200": { "description": "OK" }, "404": { "description": "Not found" } }
              },
              "post": {
                "tags": ["Users"],
                "summary": "Replace a user",
                "requestBody": { "content": { "application/json": {} } },
                "responses": { "200": { "description": "OK" } }
              }
            }
          }
        }
        """;

    /// <summary>Reads a JSON spec from a temp file and produces one page per tag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsJsonSpecFile()
    {
        var dir = Directory.CreateTempSubdirectory("nstd-oas-");
        try
        {
            var path = Path.Combine(dir.FullName, "api.json");
            await File.WriteAllTextAsync(path, Spec);
            var loader = new OpenApiContentLoader(new FilePath(path), (PathSegment)"reference");

            var pages = await loader.LoadAsync(new(default), CancellationToken.None);

            await Assert.That(pages.Length).IsEqualTo(1);
            await Assert.That(pages[0].RelativePath.Value).IsEqualTo("reference/users.md");
            var md = Encoding.UTF8.GetString(pages[0].MarkdownBytes);
            await Assert.That(md).Contains("title: \"Users\"");
            await Assert.That(md).Contains("## GET /users/{id}");
            await Assert.That(md).Contains("## POST /users/{id}");
            await Assert.That(md).Contains("| id | path | string | yes | User id |");
            await Assert.That(md).Contains("**Request body:** `application/json`");
            await Assert.That(md).Contains("- `404` — Not found");
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>Resolves a relative YAML specification against the input root.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsRelativeYamlSpecFile(CancellationToken cancellationToken)
    {
        var dir = Directory.CreateTempSubdirectory("nstd-oas-");
        try
        {
            var path = Path.Combine(dir.FullName, "api.yaml");
            const string Yaml = "openapi: 3.0.0\npaths:\n  /ping:\n    get:\n      tags:\n        - Health\n"
                                + "      summary: Ping\n      responses:\n        '200':\n          description: OK\n";
            await File.WriteAllTextAsync(path, Yaml, cancellationToken);
            var loader = new OpenApiContentLoader(new FilePath("api.yaml"), (PathSegment)"api");

            var pages = await loader.LoadAsync(new(dir.FullName), cancellationToken);

            await Assert.That(pages.Length).IsEqualTo(1);
            await Assert.That(pages[0].RelativePath.Value).IsEqualTo("api/health.md");
            await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).Contains("## GET /ping");
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>An empty source or JSON array has no paths and yields no pages.</summary>
    /// <param name="contents">Specification contents.</param>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("")]
    [Arguments(" \t\n")]
    [Arguments("[]")]
    public async Task LoadAsync_SourceWithoutSpecObject_ReturnsEmpty(string contents, CancellationToken cancellationToken)
    {
        var dir = Directory.CreateTempSubdirectory("nstd-oas-empty-");
        try
        {
            var path = Path.Combine(dir.FullName, "openapi");
            await File.WriteAllTextAsync(path, contents, cancellationToken);
            var loader = new OpenApiContentLoader(new FilePath(path), default);

            await Assert.That(await loader.LoadAsync(new(default), cancellationToken)).IsEmpty();
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>A missing relative specification reports the filename without requiring an input root.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LoadAsync_MissingRelativeSpec_ReportsFilename(CancellationToken cancellationToken)
    {
        var missing = $"missing-openapi-{Guid.NewGuid():N}.json";
        var loader = new OpenApiContentLoader(new FilePath(missing), default);

        var error = await Assert.That(async () => _ = await loader.LoadAsync(new(default), cancellationToken)).Throws<ContentLoaderException>();

        await Assert.That(error!.Message).Contains(missing);
    }

    /// <summary>The default HTTP transport rejects a non-HTTP scheme without making a request.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LoadAsync_DefaultTransport_RejectsUnsupportedScheme(CancellationToken cancellationToken)
    {
        var loader = new OpenApiContentLoader(new UrlPath("file:///unused-openapi.json"), default);

        await Assert.That(loader.Name.SequenceEqual("openapi"u8)).IsTrue();
        await Assert.That(async () => _ = await loader.LoadAsync(new(default), cancellationToken)).Throws<NotSupportedException>();
    }

    /// <summary>A spec with no paths yields no pages.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SpecWithoutPathsYieldsNothing()
    {
        var pages = OpenApiPageBuilder.Build("{\"openapi\":\"3.0.0\"}"u8.ToArray(), "x"u8);
        await Assert.That(pages).IsEmpty();
    }

    /// <summary>Untagged operations land on a <c>default</c> page.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UntaggedOperationsGoToDefault()
    {
        var pages = OpenApiPageBuilder.Build(
            [.. "{\"paths\":{\"/x\":{\"get\":{\"summary\":\"x\",\"responses\":{\"200\":{\"description\":\"OK\"}}}}}}"u8],
            "ref"u8);
        await Assert.That(pages.Length).IsEqualTo(1);
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("ref/default.md");
    }

    /// <summary>Constructing with neither a file nor a URL is rejected.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RequiresExactlyOneSource() =>
        await Assert.That(static () => new OpenApiContentLoader(default(FilePath), default))
            .Throws<ArgumentException>();

    /// <summary>Success and HTTP failure leave factory-provided clients usable by their owner.</summary>
    /// <param name="fails">Whether the transport returns an HTTP error.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task LoadAsync_FactoryClient_RemainsCallerOwned(bool fails, CancellationToken cancellationToken)
    {
        var status = fails ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK;
        using var fixture = new OpenApiHttpClientFixture(status, Spec);
        var client = fixture.Client;
        var endpoint = new Uri("https://openapi.example.test/spec");
        using var initialResponse = await client.GetAsync(endpoint, cancellationToken);
        await Assert.That(initialResponse.StatusCode).IsEqualTo(status);
        var logger = new FetchFailureLogger();
        var loader = new OpenApiContentLoader(new UrlPath(endpoint.AbsoluteUri), new("api"), () => client, logger);

        if (fails)
        {
            var error = await Assert.That(async () => _ = await loader.LoadAsync(new(default), cancellationToken)).Throws<ContentLoaderException>();
            await logger.AssertFailureAsync(Encoding.UTF8.GetString(loader.Name), endpoint.AbsoluteUri, error);
        }
        else
        {
            var pages = await loader.LoadAsync(new(default), cancellationToken);
            await Assert.That(pages).HasSingleItem();
            await Assert.That(pages[0].RelativePath.Value).IsEqualTo("api/users.md");
        }

        using var finalResponse = await client.GetAsync(endpoint, cancellationToken);
        await Assert.That(finalResponse.StatusCode).IsEqualTo(status);
    }
}
