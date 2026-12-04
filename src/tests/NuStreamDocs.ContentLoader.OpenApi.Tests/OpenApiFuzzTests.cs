// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;

namespace NuStreamDocs.ContentLoader.OpenApi.Tests;

/// <summary>Checks OpenAPI rendering and source options with shrinkable generated documents.</summary>
public class OpenApiFuzzTests
{
    /// <summary>Sample count for a pure parsing property.</summary>
    private const int ParserSamples = 256;

    /// <summary>Sample count for the local file and HTTP fixture property.</summary>
    private const int LoaderSamples = 64;

    /// <summary>Limits identifier bytes in generated specifications.</summary>
    private const int IdentifierLength = 16;

    /// <summary>Fixed PCG seed so both target frameworks replay the same generated cases.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>JSON property with a nested value after the operations.</summary>
    private const string DocumentTail = "\"components\":{\"schemas\":[null,{\"id\":3}]}}";

    /// <summary>Equivalent key encodings and field order produce the same page and operation headings.</summary>
    [Test]
    public void Build_EquivalentEncodings_PreservePageBytes()
    {
        const int MaximumOperations = 12;
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, IdentifierLength], Gen.Int[1, MaximumOperations], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (name, operationCount, prefix) = sample;
                    var routePrefix = prefix ? "reference/"u8 : default;
                    var plain = OpenApiPageBuilder.Build(FormatSpec(name, operationCount, false), routePrefix);
                    var escaped = OpenApiPageBuilder.Build(FormatSpec(name, operationCount, true), routePrefix);
                    if (plain is not [var page] || escaped is not [var alternate] || page.RelativePath != alternate.RelativePath
                        || !page.MarkdownBytes.AsSpan().SequenceEqual(alternate.MarkdownBytes))
                    {
                        return false;
                    }

                    var expectedRoute = $"{(prefix ? "reference/" : string.Empty)}{name.ToLowerInvariant()}-catalog.md";
                    if (page.RelativePath.Value != expectedRoute)
                    {
                        return false;
                    }

                    var markdown = Encoding.UTF8.GetString(page.MarkdownBytes);
                    return ContainsOperationHeadings(markdown, name, operationCount);
                },
                seed: Seed,
                iter: ParserSamples,
                threads: 1);
    }

    /// <summary>A complete operations object is insufficient when the rest of the document is malformed.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Build_InvalidTail_RejectsDocument() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, IdentifierLength], Gen.Int[1, DocumentTail.Length], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (name, trailingBytes, extraRootValue) = sample;
                    var content = $"{{\"paths\":{{\"/{name}\":{{\"get\":{{}}}}}},{DocumentTail}";
                    using var validDocument = JsonDocument.Parse(content);
                    var invalid = extraRootValue ? $"{content} {trailingBytes}" : content[..^trailingBytes];
                    return RejectsMalformedJson(Encoding.UTF8.GetBytes(invalid));
                },
                seed: Seed,
                iter: ParserSamples,
                threads: 1);

    /// <summary>Distinct tags that normalize to the same slug must not overwrite each other's pages.</summary>
    [Test]
    public void Build_CollidingTagSlugs_KeepsDistinctPages()
    {
        const int MaximumTags = 20;
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, IdentifierLength], Gen.Int[2, MaximumTags], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (name, tagCount, includeNumberedTag) = sample;
                    var pages = OpenApiPageBuilder.Build(FormatCollidingTags(name, tagCount, includeNumberedTag), default);
                    if (pages.Length != tagCount || pages[0].RelativePath.Value != $"{name.ToLowerInvariant()}.md")
                    {
                        return false;
                    }

                    HashSet<FilePath> paths = [];
                    for (var i = 0; i < pages.Length; i++)
                    {
                        if (!paths.Add(pages[i].RelativePath) || !Encoding.UTF8.GetString(pages[i].MarkdownBytes).Contains($"## GET /entry/{i}\n", StringComparison.Ordinal))
                        {
                            return false;
                        }
                    }

                    return true;
                },
                seed: Seed,
                iter: ParserSamples,
                threads: 1);
    }

    /// <summary>File and caller-owned HTTP sources preserve the same route prefix and owned Markdown.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LoadAsync_EquivalentSourcesAndPrefixes_ReturnEquivalentPages(CancellationToken cancellationToken)
    {
        const string FileName = "spec.json";
        var directory = Directory.CreateTempSubdirectory("nstd-openapi-fuzz-");
        try
        {
            var file = Path.Combine(directory.FullName, FileName);
            await Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, IdentifierLength], Gen.Bool, Gen.Bool)
                .SampleAsync(
                    async sample =>
                    {
                        var (name, withPrefix, trailingSlash) = sample;
                        var prefix = withPrefix ? $"reference/{name}" : string.Empty;
                        var configuredPrefix = withPrefix && trailingSlash ? $"{prefix}/" : prefix;
                        var spec = Encoding.UTF8.GetString(FormatSpec(name, 1, false));
                        await File.WriteAllTextAsync(file, spec, cancellationToken);
                        var context = new ContentLoaderContext(directory.FullName);
                        var fromFile = new OpenApiContentLoader(new FilePath(FileName), new(configuredPrefix));
                        using var fixture = new OpenApiHttpClientFixture(HttpStatusCode.OK, spec);
                        var fromHttp = new OpenApiContentLoader(new UrlPath("https://openapi.example.test/spec"), new(prefix), () => fixture.Client, NullLogger.Instance);
                        var local = await fromFile.LoadAsync(context, cancellationToken);
                        var remote = await fromHttp.LoadAsync(context, cancellationToken);
                        var expectedPrefix = withPrefix ? $"{prefix}/" : string.Empty;

                        return local is [var page] && remote is [var alternate]
                            && page.RelativePath.Value == $"{expectedPrefix}{name.ToLowerInvariant()}-catalog.md"
                            && page.RelativePath == alternate.RelativePath
                            && page.MarkdownBytes.AsSpan().SequenceEqual(alternate.MarkdownBytes);
                    },
                    seed: Seed,
                    iter: LoaderSamples,
                    threads: 1);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Builds equivalent OpenAPI documents using different property encodings and field orders.</summary>
    /// <param name="name">Generated path and tag stem.</param>
    /// <param name="operations">Number of operations under the shared tag.</param>
    /// <param name="escapeKeys">Whether to escape part of the path and method names.</param>
    /// <returns>The UTF-8 specification bytes.</returns>
    private static byte[] FormatSpec(string name, int operations, bool escapeKeys)
    {
        var path = escapeKeys ? $"\\u002f{name}/caf\\u00e9" : $"/{name}/café";
        var method = escapeKeys ? "g\\u0065t" : "get";
        var tags = $"\"tags\":[null,\"\",\"{name} Catalog\",\"unused\"]";
        StringBuilder spec = new("{\"paths\":{");
        for (var i = 0; i < operations; i++)
        {
            if (i is not 0)
            {
                _ = spec.Append(',');
            }

            var summary = $"\"summary\":\"Summary-{i}\"";
            _ = spec.Append('"').Append(path).Append('/').Append(i).Append("\":{\"").Append(method).Append("\":{");
            var firstField = escapeKeys ? summary : tags;
            var secondField = escapeKeys ? tags : summary;
            _ = spec.Append(firstField).Append(',').Append(secondField);
            _ = spec.Append("}}");
        }

        return Encoding.UTF8.GetBytes(spec.Append("}}").ToString());
    }

    /// <summary>Creates one differently punctuated tag per operation.</summary>
    /// <param name="name">Slug shared by the tags after normalization.</param>
    /// <param name="tags">Number of tag pages to generate.</param>
    /// <param name="includeNumberedTag">Whether a literal tag occupies the first suffix.</param>
    /// <returns>UTF-8 OpenAPI bytes.</returns>
    private static byte[] FormatCollidingTags(string name, int tags, bool includeNumberedTag)
    {
        StringBuilder spec = new("{\"paths\":{");
        for (var i = 0; i < tags; i++)
        {
            if (i is not 0)
            {
                _ = spec.Append(',');
            }

            var ending = i is 1 && includeNumberedTag ? "-2" : new string('!', i);
            _ = spec.Append($"\"/entry/{i}\":{{\"get\":{{\"tags\":[\"{name}{ending}\"]}}}}");
        }

        return Encoding.UTF8.GetBytes(spec.Append("}}").ToString());
    }

    /// <summary>Checks that every generated operation occurs once in its input order.</summary>
    /// <param name="markdown">Rendered reference text.</param>
    /// <param name="name">Path stem.</param>
    /// <param name="operations">Expected operation count.</param>
    /// <returns>True when the operation headings and summaries match.</returns>
    private static bool ContainsOperationHeadings(string markdown, string name, int operations)
    {
        StringBuilder expected = new($"---\ntitle: \"{name} Catalog\"\n---\n\n# {name} Catalog\n\n");
        for (var i = 0; i < operations; i++)
        {
            _ = expected.Append($"## GET /{name}/café/{i}\n\nSummary-{i}\n\n");
        }

        return markdown == expected.ToString();
    }

    /// <summary>Checks the exception contract for invalid UTF-8 JSON input.</summary>
    /// <param name="spec">Invalid specification bytes.</param>
    /// <returns>True when the parser reports a wrapped JSON failure.</returns>
    private static bool RejectsMalformedJson(byte[] spec)
    {
        try
        {
            _ = OpenApiPageBuilder.Build(spec, default);
            return false;
        }
        catch (ContentLoaderException exception)
        {
            return exception.InnerException is JsonException;
        }
    }
}
