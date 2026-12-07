// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.LinkValidator.Tests;

/// <summary>Exercises asset validation against recorded pages and actual site output.</summary>
public class AssetReferenceValidatorTests
{
    /// <summary>A long directory name that still fits in the initial normalization buffer.</summary>
    private const int LongSegmentLength = 700;

    /// <summary>Length that does not fit in the initial scratch buffer at all.</summary>
    private const int JoinOverflowLength = 1300;

    /// <summary>Site index filename used by test pages.</summary>
    private const string IndexPage = "index.html";

    /// <summary>Absolute, relative, and query-qualified paths match the same on-disk asset.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ExistingTargetsDoNotWarnAndMissingAliasesAreDeduplicated(CancellationToken cancellationToken)
    {
        var site = Directory.CreateTempSubdirectory("nstd-link-assets-");
        try
        {
            _ = site.CreateSubdirectory("guide");
            _ = site.CreateSubdirectory("images");
            await File.WriteAllTextAsync(Path.Combine(site.FullName, "images", "cover.svg"), "<svg/>", cancellationToken);
            const string Html = """
                                <img src="/images/cover.svg?version=2#shape">
                                <img src="/temp/../images/./cover.svg">
                                <img src="../images/./cover.svg#shape">
                                <img src="../images/missing.svg?v=2">
                                <a href="/images/missing.svg">same destination</a>
                                """;
            var longAlias = $"<img src=\"../{new string('x', JoinOverflowLength)}/../images/cover.svg\">";
            await File.WriteAllTextAsync(Path.Combine(site.FullName, "guide", IndexPage), Html + longAlias, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(site.FullName, IndexPage), "<p>No assets</p>", cancellationToken);

            var corpus = await ValidationCorpus.BuildAsync(site.FullName, 1, cancellationToken);
            var result = await AssetReferenceValidator.ValidateAsync(corpus, 1, cancellationToken);
            await Assert.That(result.Length).IsEqualTo(1);
            await Assert.That(result[0].SourcePage.Value).IsEqualTo("guide/index.html");
            await Assert.That(result[0].Message.Value).Contains("images/missing.svg");
        }
        finally
        {
            site.Delete(recursive: true);
        }
    }

    /// <summary>Empty path components, redundant separators, and parent segments have predictable targets.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task EmptyPathsAreIgnoredAndRootPathsNormalize(CancellationToken cancellationToken)
    {
        byte[][] assets = [[], "#view"u8.ToArray(), "?version=1"u8.ToArray(), "./../temp/../icon.png#v"u8.ToArray(), "///icon.png"u8.ToArray()];
        var page = ValidationCorpus.Scan("index.html"u8.ToArray(), []) with { InternalAssets = assets };
        var result = await AssetReferenceValidator.ValidateAsync(ForPage(page), 1, cancellationToken);
        await Assert.That(result.Length).IsEqualTo(1);
        await Assert.That(result[0].Message.Value).IsEqualTo("Local asset target 'icon.png' is not on disk under the site output.");
    }

    /// <summary>A slash-only source names the output root, not a file.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task OutputRootIsNotAnAssetFile(CancellationToken cancellationToken)
    {
        var page = ValidationCorpus.Scan("index.html"u8.ToArray(), "<img src=\"/\">"u8);
        var result = await AssetReferenceValidator.ValidateAsync(ForPage(page), 1, cancellationToken);
        await Assert.That(result.Length).IsEqualTo(1);
        await Assert.That(result[0].Link.Value).IsEqualTo("/");
    }

    /// <summary>A path ending at a directory cannot resolve to a regular file with the same name.</summary>
    /// <param name="cancellationToken">Cancels the site scan and validation.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task DirectoryAliasesDoNotMatchRegularFiles(CancellationToken cancellationToken)
    {
        var site = Directory.CreateTempSubdirectory("nstd-directory-alias-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(site.FullName, "icon.svg"), "<svg/>", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(site.FullName, ".x"), string.Empty, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(site.FullName, "x"), string.Empty, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(site.FullName, "xy"), string.Empty, cancellationToken);
            const string Html = """
                                <img src="/icon.svg/">
                                <img src="icon.svg/.">
                                <img src="/icon.svg/subdir/..">
                                <img src="/icon.svg">
                                <img src="/.x"><img src="/x"><img src="/xy">
                                """;
            await File.WriteAllTextAsync(Path.Combine(site.FullName, IndexPage), Html, cancellationToken);
            var pages = await ValidationCorpus.BuildAsync(site.FullName, 1, cancellationToken);
            var diagnostics = await AssetReferenceValidator.ValidateAsync(pages, 1, cancellationToken);
            await Assert.That(diagnostics.Length).IsEqualTo(1);
            await Assert.That(diagnostics[0].Message.Value).Contains("'icon.svg/'");
        }
        finally
        {
            site.Delete(recursive: true);
        }
    }

    /// <summary>Paths within and beyond the initial buffer produce the same canonical diagnostic.</summary>
    /// <param name="pagePath">Source page URL.</param>
    /// <param name="segmentLength">Length of the synthetic removable path segment.</param>
    /// <param name="expected">Final canonical asset path.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(IndexPage, JoinOverflowLength, "icon.png")]
    [Arguments("guide/index.html", LongSegmentLength, "guide/icon.png")]
    [Arguments("guide/index.html", JoinOverflowLength, "guide/icon.png")]
    public async Task LongPathsUseTheSameNormalization(string pagePath, int segmentLength, string expected, CancellationToken cancellationToken)
    {
        var asset = Encoding.UTF8.GetBytes($"{new string('x', segmentLength)}/../icon.png");
        var page = ValidationCorpus.Scan(Encoding.UTF8.GetBytes(pagePath), []) with { InternalAssets = [asset] };
        var result = await AssetReferenceValidator.ValidateAsync(ForPage(page), 1, cancellationToken);
        await Assert.That(result.Length).IsEqualTo(1);
        await Assert.That(result[0].Message.Value).Contains($"'{expected}'");
    }

    /// <summary>Builds a site inventory around the supplied page.</summary>
    /// <param name="page">Page to validate.</param>
    /// <returns>A site containing the page and no disk assets.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ValidationCorpus ForPage(PageLinks page) =>
        ValidationCorpus.FromPages(new Dictionary<byte[], PageLinks>(ByteArrayComparer.Instance) { [page.PageUrl] = page });
}
