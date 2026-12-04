// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Nav;

namespace NuStreamDocs.Config.MkDocs.Tests;

/// <summary>Checks generated UTF-8 YAML configuration against independent metadata and navigation models.</summary>
public class MkDocsConfigModelFuzzTests
{
    /// <summary>Fixed starting seed.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Examples per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum count of generated navigation pages.</summary>
    private const int MaximumPages = 6;

    /// <summary>Maximum length of a generated identifier.</summary>
    private const int MaximumWordLength = 16;

    /// <summary>Gets safe ASCII identifiers to combine with punctuation and non-ASCII text.</summary>
    private static Gen<string> Words => Gen.String[Gen.Char.AlphaNumeric, 1, MaximumWordLength];

    /// <summary>Both reader overloads and the builder consume the same generated site settings.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>The property test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ReadsAndAppliesGeneratedMetadata(CancellationToken cancellationToken) =>
        Gen.Select(Words, Words, Gen.Bool, Gen.Bool, Gen.Bool).SampleAsync(
            async (name, theme, directoryUrls, nestTheme, useCrLf) =>
            {
                var siteName = $"Café: {name} # guide";
                var url = $"https://docs.example.test/{name}/";
                var author = $"Équipe {name}";
                var yamlTheme = nestTheme ? $"theme:\n  name: {theme}" : $"theme: '{theme}'";
                var yaml = $"site_name: \"{siteName}\"\nsite_url: {url}\nsite_author: '{author}'\nuse_directory_urls: {(directoryUrls ? "true" : "false")}\n{yamlTheme}";
                var bytes = Encoding.UTF8.GetBytes(useCrLf ? yaml.Replace("\n", "\r\n", StringComparison.Ordinal) : yaml);
                var expected = new MkDocsConfig(siteName, url, theme, directoryUrls, author);
                MkDocsConfigReader reader = new();
                await using MemoryStream stream = new(bytes);

                await Assert.That(reader.Read(bytes)).IsEqualTo(expected);
                await Assert.That(await reader.ReadAsync(stream, cancellationToken)).IsEqualTo(expected);
                var builder = new DocBuilder().UseMkDocsConfig(bytes);
                await Assert.That(Encoding.UTF8.GetString(builder.SiteName())).IsEqualTo(siteName);
                await Assert.That(Encoding.UTF8.GetString(builder.SiteUrl())).IsEqualTo(url);
                await Assert.That(Encoding.UTF8.GetString(builder.SiteAuthor())).IsEqualTo(author);
                await Assert.That(builder.UseDirectoryUrlsEnabled).IsEqualTo(directoryUrls);
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Curated navigation preserves entry kinds, titles, paths and source order.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void NavigationKeepsGeneratedHierarchyAndOrder() =>
        Gen.Select(Words, Words.Array[1, MaximumPages]).Sample(
            VerifyNavigation,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>A root sequence is rejected as a site configuration, even with generated valid list items.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>The property test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RejectsRootSequence(CancellationToken cancellationToken) =>
        Words.SampleAsync(
            async name =>
            {
                var source = Encoding.UTF8.GetBytes($"# no top-level key\n- '{name}'");
                MkDocsConfigReader reader = new();
                await using MemoryStream stream = new(source);
                await Assert.That(() => reader.Read(source)).Throws<InvalidOperationException>();
                await Assert.That(async () => { _ = await reader.ReadAsync(stream, cancellationToken); }).Throws<InvalidOperationException>();
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Hashes inside quoted YAML values survive, while trailing comments do not become metadata.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>The property test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task QuotedValueSeparatesContentFromComment(CancellationToken cancellationToken) =>
        Gen.Select(Words, Gen.Bool).SampleAsync(
            async (name, singleQuote) =>
            {
                var value = $"Café # {name}";
                var quote = singleQuote ? '\'' : '"';
                var source = Encoding.UTF8.GetBytes($"site_name: {quote}{value}{quote} # comment {quote}");
                MkDocsConfigReader reader = new();
                await using MemoryStream stream = new(source);
                await Assert.That(reader.Read(source).SiteName).IsEqualTo(value);
                await Assert.That((await reader.ReadAsync(stream, cancellationToken)).SiteName).IsEqualTo(value);
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Only a separated hash after a complete quoted YAML value begins a comment.</summary>
    /// <param name="raw">The YAML value and its trailing text.</param>
    /// <param name="expected">Expected site name.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("'Guide''s # text' # comment", "Guide''s # text")]
    [Arguments("\"Guide\\\"s # text\" # comment", """Guide\"s # text""")]
    [Arguments("'unfinished # text", "'unfinished # text")]
    [Arguments("'Guide # text'#adjacent", "'Guide # text'#adjacent")]
    [Arguments("'Guide # text' suffix # comment", "'Guide # text' suffix # comment")]
    public async Task QuotedCommentBoundaries(string raw, string expected)
    {
        MkDocsConfigReader reader = new();
        await Assert.That(reader.Read(Encoding.UTF8.GetBytes($"site_name: {raw}")).SiteName).IsEqualTo(expected);
    }

    /// <summary>Compares the parsed tree to the section and page list used to build it.</summary>
    /// <param name="section">Title suffix of the nested section.</param>
    /// <param name="pages">Pages in source order.</param>
    /// <returns>True when the tree matches the input model.</returns>
    private static bool VerifyNavigation(string section, string[] pages)
    {
        var yaml = new StringBuilder($"nav:\n  - index.md\n  - \"Guides: {section}\":\n      - Reference:\n");
        for (var i = 0; i < pages.Length; i++)
        {
            _ = yaml.Append($"          - 'Page {i}: {pages[i]}': pages/{i}-{pages[i]}.md\n");
        }

        var nav = NavOptions.Default.FromMkDocsYaml(Encoding.UTF8.GetBytes(yaml.ToString())).CuratedEntries;
        return nav is [{ Title: [], Path: var home }, { IsSection: true, Title: var title, Children: [var nested] }]
            && home.AsSpan().SequenceEqual("index.md"u8)
            && Encoding.UTF8.GetString(title) == $"Guides: {section}"
            && nested.IsSection
            && nested.Title.AsSpan().SequenceEqual("Reference"u8)
            && VerifyPages(nested.Children, pages);
    }

    /// <summary>Checks the generated leaf entries and their source order.</summary>
    /// <param name="actual">Parsed entries under the second section level.</param>
    /// <param name="pages">Generated page paths.</param>
    /// <returns>True when the parsed leaves match the generated model.</returns>
    private static bool VerifyPages(NavEntry[] actual, string[] pages)
    {
        if (actual.Length != pages.Length)
        {
            return false;
        }

        for (var i = 0; i < pages.Length; i++)
        {
            var child = actual[i];
            if (child.IsSection || Encoding.UTF8.GetString(child.Title) != $"Page {i}: {pages[i]}"
                || Encoding.UTF8.GetString(child.Path) != $"pages/{i}-{pages[i]}.md")
            {
                return false;
            }
        }

        return true;
    }
}
