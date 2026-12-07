// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Links;

namespace NuStreamDocs.Tags.Tests;

/// <summary>Checks the published tag landing page and links in both URL modes.</summary>
public class TagsRecordContractTests
{
    /// <summary>Filename used for a directory URL in the published site.</summary>
    private const string IndexFile = "index.html";

    /// <summary>Output folder for tag pages.</summary>
    private const string TopicDirectory = "topics";

    /// <summary>Tag used when the landing and listing names differ.</summary>
    private const string Subject = "subject";

    /// <summary>Visible backlink text on a listing.</summary>
    private const string Backlink = "All tags";

    /// <summary>Authored page containing the tag.</summary>
    private const string TaggedPage = "page.md";

    /// <summary>Markdown page carrying one tag.</summary>
    private const string TaggedMarkdown = "---\ntags: [subject]\n---\n# Document\n";

    /// <summary>An authored page at the same flat destination cannot replace the generated landing page.</summary>
    /// <param name="directoryUrls">Whether the authored route has a separate directory.</param>
    /// <param name="cancellationToken">Cancels fixture creation and readback.</param>
    /// <returns>The generated and authored output checks.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task TheLandingPageReservesItsPublishedFilename(bool directoryUrls, CancellationToken cancellationToken)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var docs = root.CreateSubdirectory("docs");
            var site = root.CreateSubdirectory("site").FullName;
            var authored = Path.Combine(docs.CreateSubdirectory(TopicDirectory).FullName, "landing.md");
            const string Article = "# Authored article";
            await File.WriteAllTextAsync(authored, Article, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(docs.FullName, TaggedPage), TaggedMarkdown, cancellationToken);
            const string Landing = "landing.html";
            _ = await new DocBuilder().WithInput(docs.FullName).WithOutput(site).UseDirectoryUrls(directoryUrls)
                .UseMarkdownLinks().UsePlugin(new TagsPlugin(new(TopicDirectory, Landing))).BuildAsync(cancellationToken);
            var index = Path.Combine(site, TopicDirectory, Landing);
            var html = await File.ReadAllTextAsync(index, cancellationToken);
            await Assert.That(LinkFor(html, Subject)).IsNotEmpty();
            await Assert.That(await File.ReadAllTextAsync(authored, cancellationToken)).IsEqualTo(Article);
            await Assert.That(File.Exists(Path.Combine(site, TopicDirectory, "landing", IndexFile))).IsEqualTo(directoryUrls);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>An empty index filename publishes index.html in both publishing paths.</summary>
    /// <param name="folder">Relative output folder, or empty for the site root.</param>
    /// <param name="cancellationToken">Cancels reading the generated index.</param>
    /// <returns>The published default index check.</returns>
    [Test]
    [Arguments(TopicDirectory)]
    [Arguments("")]
    public async Task EmptyIndexNameFallsBackToTheDefault(string folder, CancellationToken cancellationToken)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var options = new TagsOptions(folder, default);
            TagsIndexWriter.Write(root.FullName, options, [new("one"u8.ToArray(), "page.html"u8.ToArray(), "Page"u8.ToArray())]);
            var html = await File.ReadAllTextAsync(Path.Combine(root.FullName, folder, IndexFile), cancellationToken);
            await Assert.That(LinkFor(html, "one")).IsEqualTo("one.html");

            var docs = root.CreateSubdirectory("docs").FullName;
            var site = root.CreateSubdirectory("site").FullName;
            await File.WriteAllTextAsync(Path.Combine(docs, TaggedPage), TaggedMarkdown, cancellationToken);
            _ = await new DocBuilder().WithInput(docs).WithOutput(site).UseDirectoryUrls(false)
                .UseMarkdownLinks().UsePlugin(new TagsPlugin(options)).BuildAsync(cancellationToken);
            var index = Path.Combine(site, folder, IndexFile);
            var listing = Path.Combine(site, folder, "subject.html");
            await Assert.That(ResolvesTo(new(index), LinkFor(await File.ReadAllTextAsync(index, cancellationToken), Subject), listing)).IsTrue();
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>Changing the literal destination removes only the old generated file and preserves the authored Markdown page.</summary>
    /// <param name="directoryUrls">URL policy applied to the authored page.</param>
    /// <param name="cancellationToken">Cancels creating the site and reading its output.</param>
    /// <returns>The cache-hit, ownership and cleanup checks.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RenamingALiteralOutputPreservesItsAuthoredNeighbour(bool directoryUrls, CancellationToken cancellationToken)
    {
        const string Old = "before.md";
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var docs = root.CreateSubdirectory("docs");
            var site = root.CreateSubdirectory("site").FullName;
            var virtualDir = docs.CreateSubdirectory(TopicDirectory);
            await File.WriteAllTextAsync(Path.Combine(docs.FullName, TaggedPage), TaggedMarkdown, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(virtualDir.FullName, Old), "# Authored neighbour", cancellationToken);
            Task<int> Build(string name) => new DocBuilder().WithInput(docs.FullName).WithOutput(site).UseDirectoryUrls(directoryUrls)
                .UseMarkdownLinks().UsePlugin(new TagsPlugin(new(TopicDirectory, name))).BuildAsync(cancellationToken);

            _ = await Build(Old);
            var oldPage = Path.Combine(site, TopicDirectory, Old);
            var recorded = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(oldPage, recorded);
            _ = await Build(Old);
            await Assert.That(File.GetLastWriteTimeUtc(oldPage)).IsEqualTo(recorded);
            const string Next = "after.htm";
            _ = await Build(Next);
            var neighbour = directoryUrls ? Path.Combine(site, TopicDirectory, "before", IndexFile) : Path.Combine(site, TopicDirectory, "before.html");
            await Assert.That(File.Exists(oldPage)).IsFalse();
            await Assert.That(File.Exists(Path.Combine(site, TopicDirectory, Next))).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(neighbour, cancellationToken)).Contains("Authored neighbour");
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>Tag filenames cannot redirect publication to another folder.</summary>
    /// <param name="folder">Configured tag directory.</param>
    /// <param name="name">Configured index name.</param>
    /// <param name="parameter">Rejected option.</param>
    /// <returns>The rejected option check.</returns>
    [Test]
    [Arguments("topics", "../elsewhere", nameof(TagsOptions.IndexFileName))]
    [Arguments("topics", "/outside", nameof(TagsOptions.IndexFileName))]
    [Arguments("topics", "sub\\file", nameof(TagsOptions.IndexFileName))]
    [Arguments("../elsewhere", "page.html", nameof(TagsOptions.OutputSubdirectory))]
    [Arguments("C:/elsewhere", "page.html", nameof(TagsOptions.OutputSubdirectory))]
    public async Task TagPathsRemainWithinTheSite(string folder, string name, string parameter)
    {
        var options = new TagsOptions(folder, name);
        var error = Assert.Throws<ArgumentException>(() => GC.KeepAlive(new TagsPlugin(options)));
        await Assert.That(error.ParamName).IsEqualTo(parameter);
    }

    /// <summary>Filenames that are not ordinary HTML page names keep their exact spelling and both links resolve.</summary>
    /// <param name="fileName">Configured literal filename.</param>
    /// <param name="directoryUrls">Whether ordinary Markdown pages use directory URLs.</param>
    /// <param name="cancellationToken">Cancels building and file reads.</param>
    /// <returns>The build and link checks.</returns>
    [Test]
    [Arguments("archive.htm", false)]
    [Arguments("archive.htm", true)]
    [Arguments("archive", false)]
    [Arguments("archive", true)]
    [Arguments("archive.md", false)]
    [Arguments("archive.md", true)]
    [Arguments("archive.HTML", false)]
    [Arguments("archive.HTML", true)]
    public async Task LiteralLandingFilenameIsPreserved(string fileName, bool directoryUrls, CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var docs = directory.CreateSubdirectory("docs").FullName;
            var site = Path.Combine(directory.FullName, "site");
            await File.WriteAllTextAsync(Path.Combine(docs, TaggedPage), TaggedMarkdown, cancellationToken);
            var options = new TagsOptions(TopicDirectory, fileName);
            _ = await new DocBuilder().WithInput(docs).WithOutput(site).UseDirectoryUrls(directoryUrls)
                .UseMarkdownLinks().UsePlugin(new TagsPlugin(options)).BuildAsync(cancellationToken);
            var index = Path.Combine(site, TopicDirectory, fileName);
            var listing = directoryUrls ? Path.Combine(site, TopicDirectory, Subject, IndexFile) : Path.Combine(site, TopicDirectory, "subject.html");
            var indexHtml = await File.ReadAllTextAsync(index, cancellationToken);
            var listingHtml = await File.ReadAllTextAsync(listing, cancellationToken);
            await Assert.That(ResolvesTo(new(index), LinkFor(indexHtml, Subject), listing)).IsTrue();
            await Assert.That(ResolvesTo(new(listing), LinkFor(listingHtml, Backlink), index)).IsTrue();
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>A configured landing filename is used by the build and both directions of navigation.</summary>
    /// <param name="cancellationToken">Cancels input, rendering and output reads.</param>
    /// <returns>The generated build and navigation checks.</returns>
    [Test]
    public async Task LandingFilenameAndListingLinksAgree(CancellationToken cancellationToken)
    {
        const int Samples = 20;
        const int MaximumLength = 12;
        var label = Gen.String[Gen.Char['a', 'z'], 1, MaximumLength];
        await Gen.Select(label, Gen.Bool, Gen.Bool, Gen.Bool).SampleAsync(
            async (name, custom, directoryUrls, collision) =>
            {
                var directory = Directory.CreateTempSubdirectory();
                try
                {
                    var docs = directory.CreateSubdirectory("docs").FullName;
                    var site = Path.Combine(directory.FullName, "site");
                    var customStem = collision ? $"all-{name}" : $"all {name}(é)&";
                    var stem = custom ? customStem : "index";
                    var tag = collision ? stem : Subject;
                    var listingStem = collision ? $"_{tag}" : tag;
                    var options = new TagsOptions(TopicDirectory, $"{stem}.html");
                    await File.WriteAllTextAsync(Path.Combine(docs, TaggedPage), $"---\ntags: [{tag}]\n---\n# Document\n", cancellationToken);
                    _ = await new DocBuilder().WithInput(docs).WithOutput(site).UseDirectoryUrls(directoryUrls)
                        .UseMarkdownLinks().UsePlugin(new TagsPlugin(options)).BuildAsync(cancellationToken);

                    var topics = Path.Combine(site, TopicDirectory);
                    var index = Path.Combine(topics, $"{stem}.html");
                    var listing = directoryUrls ? Path.Combine(topics, listingStem, IndexFile) : Path.Combine(topics, $"{listingStem}.html");
                    var indexHtml = await File.ReadAllTextAsync(index, cancellationToken);
                    var listingHtml = await File.ReadAllTextAsync(listing, cancellationToken);
                    var indexUrl = new Uri(index);
                    var listingUrl = new Uri(listing);
                    var listingHref = LinkFor(indexHtml, tag);
                    var indexHref = LinkFor(listingHtml, Backlink);
                    if (!ResolvesTo(indexUrl, listingHref, listing) || !ResolvesTo(listingUrl, indexHref, index))
                    {
                        throw new InvalidDataException($"Index link '{listingHref}' from '{index}' to '{listing}'; listing link '{indexHref}' from '{listing}' to '{index}'.");
                    }

                    var direct = directory.CreateSubdirectory("direct").FullName;
                    TagsIndexWriter.Write(direct, options, [new(System.Text.Encoding.UTF8.GetBytes(tag), "page.html"u8.ToArray(), "Document"u8.ToArray())]);
                    var directIndex = Path.Combine(direct, TopicDirectory, $"{stem}.html");
                    var directListing = Path.Combine(direct, TopicDirectory, $"{listingStem}.html");
                    var directHtml = await File.ReadAllTextAsync(directListing, cancellationToken);
                    var directHref = LinkFor(directHtml, Backlink);
                    if (!ResolvesTo(new(directListing), directHref, directIndex))
                    {
                        throw new InvalidDataException($"Direct link '{directHref}' from '{directListing}' to '{directIndex}'.");
                    }

                    return true;
                }
                finally
                {
                    directory.Delete(true);
                }
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }

    /// <summary>Reads the href belonging to a generated tag link.</summary>
    /// <param name="html">Rendered page.</param>
    /// <param name="label">Exact link label.</param>
    /// <returns>The generated href.</returns>
    private static string LinkFor(string html, string label)
    {
        const string Href = "href=\"";
        var end = html.IndexOf($"\">{label}</a>", StringComparison.Ordinal);
        return end < 0 ? string.Empty : html[(html.LastIndexOf(Href, end, StringComparison.Ordinal) + Href.Length)..end];
    }

    /// <summary>Resolves a local href relative to the HTML page as a browser would.</summary>
    /// <param name="page">Referring page.</param>
    /// <param name="href">Link destination.</param>
    /// <param name="expected">Expected output file.</param>
    /// <returns>Whether the link resolves to the expected page.</returns>
    private static bool ResolvesTo(Uri page, string href, string expected)
    {
        if (href.Length == 0)
        {
            return false;
        }

        var origin = new UriBuilder(Uri.UriSchemeHttps, "docs.example") { Path = page.LocalPath }.Uri;
        var resolved = new Uri(origin, href);
        var published = resolved.AbsolutePath.EndsWith('/') ? new Uri(resolved, IndexFile) : resolved;
        var destination = new UriBuilder(origin) { Path = expected }.Uri;
        return published.GetComponents(UriComponents.Path, UriFormat.Unescaped) == destination.GetComponents(UriComponents.Path, UriFormat.Unescaped);
    }
}
