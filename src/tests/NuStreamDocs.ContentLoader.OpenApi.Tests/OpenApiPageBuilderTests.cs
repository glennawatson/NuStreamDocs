// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;

namespace NuStreamDocs.ContentLoader.OpenApi.Tests;

/// <summary>Verifies the generated Markdown for full and partial OpenAPI documents.</summary>
public class OpenApiPageBuilderTests
{
    /// <summary>A JSON value without usable operation objects yields no reference pages.</summary>
    /// <param name="spec">OpenAPI input.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("[]")]
    [Arguments("{\"paths\":null}")]
    [Arguments("{\"paths\":{}}")]
    [Arguments("{\"paths\":{\"/invalid\":[],\"/metadata\":{\"get\":false,\"parameters\":[],\"x-note\":{}}}}")]
    public async Task Build_NoUsableOperations_ReturnsNoPages(string spec)
    {
        var pages = OpenApiPageBuilder.Build(Encoding.UTF8.GetBytes(spec), default);

        await Assert.That(pages).IsEmpty();
    }

    /// <summary>An incomplete container raises a JSON error rather than publishing partial pages.</summary>
    /// <param name="spec">Truncated JSON input.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("{\"paths\":")]
    [Arguments("{\"paths\":{\"/ping\":")]
    [Arguments("{\"paths\":{\"/ping\":{\"get\":")]
    [Arguments("{\"paths\":{\"/one\":{\"get\":{}},\"/two\":{\"get\":{\"tags\":[\"Started\"")]
    public async Task Build_TruncatedJson_ThrowsContentLoaderException(string spec)
    {
        var input = Encoding.UTF8.GetBytes(spec);
        var error = await Assert.That(() => OpenApiPageBuilder.Build(input, default)).Throws<ContentLoaderException>();

        await Assert.That(error!.InnerException is JsonException).IsTrue();
    }

    /// <summary>Path templates and known method names render after JSON string unescaping.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Build_EscapedPropertyNames_DecodesOperationHeadings()
    {
        var pages = OpenApiPageBuilder.Build([.. """{"paths":{"\/caf\u00e9":{"g\u0065t":{"tags":["Queries"]}}}}"""u8], default);

        await Assert.That(pages).HasSingleItem();
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("queries.md");
        await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).Contains("## GET /café\n");
    }

    /// <summary>Reusing page buffers after a failed build cannot change an earlier result or leak partial operations.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Build_ReusedTagBuffers_KeepResultsIndependent()
    {
        var first = OpenApiPageBuilder.Build([.. """{"paths":{"/original":{"get":{}}}}"""u8], default);
        var expected = Encoding.UTF8.GetString(first[0].MarkdownBytes);

        await Assert.That(static () => OpenApiPageBuilder.Build([.. """{"paths":{"/partial":{"get":{}},"/invalid":"""u8], default))
            .Throws<ContentLoaderException>();

        var second = OpenApiPageBuilder.Build([.. """{"paths":{"/current":{"delete":{}}}}"""u8], default);
        await Assert.That(Encoding.UTF8.GetString(first[0].MarkdownBytes)).IsEqualTo(expected);
        var rendered = Encoding.UTF8.GetString(second[0].MarkdownBytes);
        await Assert.That(rendered).Contains("## DELETE /current");
        await Assert.That(rendered).DoesNotContain("/partial");
        await Assert.That(rendered).DoesNotContain("/original");
    }

    /// <summary>Optional operation sections are ordered, escaped, and confined to their owning page.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Build_MixedOperationFields_ProducesEscapedSectionsInOrder()
    {
        const int TagPageCount = 2;
        var spec = """
            {
              "paths": {
                "/query": {
                  "get": {
                    "responses": {"200": {"headers": {}, "description": "Good|result\r"}, "204": false},
                    "requestBody": {"required": true, "content": {"application/json": {}, "text/plain": {}}},
                    "tags": [false, "A9 \"Quoted\"\\name\nSuffix--", "unused"],
                    "deprecated": false,
                    "description": "Details",
                    "summary": "Overview",
                    "parameters": [
                      42,
                      {"name": "filter|", "in": "query", "example": [], "schema": {"format": "text", "type": "string"}},
                      {"name": "skip", "schema": false, "description": "Line\nbreak"}
                    ]
                  }
                },
                "/fallback": {"post": {"tags": ["!!!"], "requestBody": {"content": {}}, "parameters": []}}
              }
            }
            """u8;
        var pages = OpenApiPageBuilder.Build([.. spec], "api/"u8);

        await Assert.That(pages.Length).IsEqualTo(TagPageCount);
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("api/a9-quoted-name-suffix.md");
        var rendered = Encoding.UTF8.GetString(pages[0].MarkdownBytes);
        await Assert.That(rendered).StartsWith("---\ntitle: \"A9 \\\"Quoted\\\"\\\\name Suffix--\"\n---\n");
        await Assert.That(rendered).Contains("## GET /query\n\nOverview\n\nDetails\n\n| Name");
        await Assert.That(rendered).Contains("| filter\\| | query | string | no |  |");
        await Assert.That(rendered).Contains("| skip |  |  | no | Line break |");
        await Assert.That(rendered).Contains("**Request body:** `application/json`, `text/plain`\n\n**Responses:**");
        await Assert.That(rendered).Contains("`200` \u2014 Good\\|result ");
        await Assert.That(rendered).Contains("`204` \u2014 \n");
        await Assert.That(pages[1].RelativePath.Value).IsEqualTo("api/default.md");
        var fallback = Encoding.UTF8.GetString(pages[1].MarkdownBytes);
        await Assert.That(fallback).Contains("## POST /fallback");
        await Assert.That(fallback).DoesNotContain("| Name");
        await Assert.That(fallback).DoesNotContain("**Request body:**");
    }

    /// <summary>Non-string and non-container fields do not emit unusable sections.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Build_UnexpectedOptionalFieldShapes_SkipsTheirValues()
    {
        var pages = OpenApiPageBuilder.Build(
            [.. """{"paths":{"/plain":{"get":{"tags":false,"summary":null,"parameters":42,"requestBody":[],"responses":true},"post":{"requestBody":{"content":false}}}}}"""u8],
            default);

        await Assert.That(pages).HasSingleItem();
        var rendered = Encoding.UTF8.GetString(pages[0].MarkdownBytes);
        await Assert.That(rendered).IsEqualTo("---\ntitle: \"default\"\n---\n\n# default\n\n## GET /plain\n\n## POST /plain\n\n");
    }

    /// <summary>The final character of a YAML title is escaped even if no ordinary text follows it.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Build_TagEndsWithQuote_EscapesTheWholeTitle()
    {
        var pages = OpenApiPageBuilder.Build([.. """{"paths":{"/query":{"get":{"tags":["Quoted\""]}}}}"""u8], default);
        await Assert.That(pages).HasSingleItem();
        await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).StartsWith("---\ntitle: \"Quoted\\\"\"\n---\n");
    }
}
