// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;

namespace NuStreamDocs.ContentLoader.GitHub.Tests;

/// <summary>Tests Markdown entry selection and routing from GitHub tree responses.</summary>
public class GitHubTreeReaderTests
{
    /// <summary>Repository used by the tree fixtures.</summary>
    private static readonly GitHubRepoRef Repo = new([.. "acme"u8], [.. "widgets"u8], [.. "main"u8]);

    /// <summary>Only Markdown blobs within the selected source tree become raw entries.</summary>
    /// <param name="source">Source directory with or without a trailing slash.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("docs")]
    [Arguments("docs/")]
    public async Task Read_MixedNodes_IncludesOnlyMarkdownWithinSourcePrefix(string source)
    {
        var tree = """
                   {"metadata":{"tree":[]},"tree":[
                      null,
                      ["ignored"],
                      {"type":"blob"},
                      {"type":"blob","path":""},
                      {"type":"blob","path":42},
                      {"type":4,"path":"docs/untagged.md"},
                      {"type":"blob","path":"a"},
                      {"type":"blob","path":"docs-other/guide.md"},
                      {"type":"tree","path":"docs/hidden.md"},
                      {"type":"blob","path":"docs/section/caf\u00e9.MD","attributes":[{"size":1}]}
                   ]}
                   """u8;

        var entries = GitHubTreeReader.Read([.. tree], in Repo, Encoding.UTF8.GetBytes(source), "product/"u8);

        await Assert.That(entries.Length).IsEqualTo(1);
        await Assert.That(entries[0].RoutePath.Value).IsEqualTo("product/section/café.MD");
        await Assert.That(entries[0].Url.Value).IsEqualTo("https://raw.githubusercontent.com/acme/widgets/main/docs/section/café.MD");
    }

    /// <summary>A loader mounted at the root keeps repository-relative Markdown paths.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Read_EmptyPrefixes_KeepsRepositoryRelativePaths()
    {
        var entries = GitHubTreeReader.Read([.. """{"tree":[{"path":"guide.md","type":"blob"}]}"""u8], in Repo, [], []);

        await Assert.That(entries.Length).IsEqualTo(1);
        await Assert.That(entries[0].RoutePath.Value).IsEqualTo("guide.md");
        await Assert.That(entries[0].Url.Value).EndsWith("/main/guide.md");
    }

    /// <summary>Repeated path properties use the last string and do not affect later nodes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Read_RepeatedPathProperty_UsesLastPathForThatNodeOnly()
    {
        var tree = """{"tree":[{"path":"docs/first.md","path":"docs/second.md","type":"blob"},{"type":"blob"}]}"""u8;
        var entries = GitHubTreeReader.Read([.. tree], in Repo, "docs"u8, "product"u8);

        await Assert.That(entries.Length).IsEqualTo(1);
        await Assert.That(entries[0].RoutePath.Value).IsEqualTo("product/second.md");
    }

    /// <summary>A JSON value without the expected array yields no entries.</summary>
    /// <param name="json">Valid JSON without an array at the root's tree property.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("[]")]
    [Arguments("{}")]
    [Arguments("{\"tree\":42}")]
    public async Task Read_ValidJsonWithoutTreeArray_ReturnsNoEntries(string json)
    {
        var entries = GitHubTreeReader.Read(Encoding.UTF8.GetBytes(json), in Repo, [], []);

        await Assert.That(entries).IsEmpty();
    }

    /// <summary>Malformed JSON is diagnosed rather than treated as an empty tree.</summary>
    /// <param name="json">Truncated or invalid download content.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("{\"tree\":")]
    [Arguments("{\"tree\":[")]
    [Arguments("{\"tree\":[{\"type\":")]
    public async Task Read_MalformedJson_ReportsTreeFailure(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var error = await Assert.That(() => GitHubTreeReader.Read(bytes, in Repo, [], [])).Throws<ContentLoaderException>();

        await Assert.That(error?.Message).Contains("GitHub tree response is not valid JSON");
        await Assert.That(error?.InnerException is JsonException).IsTrue();
    }
}
