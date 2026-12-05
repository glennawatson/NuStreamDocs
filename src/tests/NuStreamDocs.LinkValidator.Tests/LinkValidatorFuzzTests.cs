// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;

namespace NuStreamDocs.LinkValidator.Tests;

/// <summary>Checks link inventories and local resolution with generated inputs.</summary>
public class LinkValidatorFuzzTests
{
    /// <summary>Iteration count for in-memory properties.</summary>
    private const int Samples = 128;

    /// <summary>Longest generated name component.</summary>
    private const int MaximumNameLength = 18;

    /// <summary>Largest generated count, exceeding both scanner buffer hints.</summary>
    private const int MaximumLinks = 80;

    /// <summary>Expected asset links added for each generated token.</summary>
    private const int AssetsPerName = 2;

    /// <summary>Source page used by the link resolution models.</summary>
    private const string SourcePage = "guide/index.html";

    /// <summary>Destination page used by the fragment model.</summary>
    private const string DestinationPage = "guide/target.html";

    /// <summary>Usual key scratch capacity.</summary>
    private const int KeyCapacity = 1024;

    /// <summary>Ordinary fragment below the scratch boundary.</summary>
    private const int ShortFragment = 16;

    /// <summary>Compatibility case that exceeds scratch capacity for both shapes.</summary>
    private const int OversizedFragment = 2048;

    /// <summary>Gets fragment sizes ending just below and at each scratch boundary, plus short and oversized cases.</summary>
    private static Gen<int> FragmentLengths
    {
        get
        {
            const int SamePageLimit = KeyCapacity - 1;
            var crossPageLimit = SamePageLimit - DestinationPage.Length;
            return Gen.OneOf(ShortFragment, crossPageLimit - 1, crossPageLimit, SamePageLimit - 1, SamePageLimit, OversizedFragment);
        }
    }

    /// <summary>Gets safe random file and anchor names.</summary>
    private static Gen<string> Names => Gen.String[Gen.Char.AlphaNumeric, 1, MaximumNameLength];

    /// <summary>Scanning preserves source order in each link category and finds the expected anchors.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ScannedInventoryPreservesGeneratedLinks() => Names.Array[0, MaximumLinks].Sample(ScannedInventoryMatches, iter: Samples);

    /// <summary>Malformed trailing attributes never return a range outside the captured HTML.</summary>
    [Test]
    public void ExtractorsNeverReadBeyondTruncatedInput()
    {
        const int MaximumBytes = 256;
        Gen.Byte.Array[0, MaximumBytes].Sample(
            static tail =>
            {
                byte[] bytes = [.. "<h2 id=\"id\">Hello</h2><a href=\"broken"u8, .. tail];
                ByteRange[][] results =
                [
                    LinkExtractor.ExtractHrefRanges(bytes),
                    LinkExtractor.ExtractSrcRanges(bytes),
                    LinkExtractor.ExtractIdRanges(bytes),
                    LinkExtractor.ExtractHeadingIdRanges(bytes),
                    LinkExtractor.ExtractDeprecatedNameAnchorRanges(bytes),
                ];
                foreach (var ranges in results)
                {
                    foreach (var range in ranges)
                    {
                        _ = range.AsSpan(bytes);
                    }
                }
            },
            iter: Samples);
    }

    /// <summary>Query parameters do not change the page or anchor targeted by a local hyperlink.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RelativeAndSamePageQueriesPreserveTargets(CancellationToken cancellationToken) =>
        Names.SampleAsync(
            async name =>
            {
                var source = Page(SourcePage, $"""
                    <h2 id="main">Main</h2>
                    <a href="entry-{name}.html?view={name}#main">Other</a>
                    <a href="?view=menu//{name}#main">Same</a>
                    """);
                var destination = Page($"guide/entry-{name}.html", "<h2 id=\"main\">Main</h2>");
                var results = await InternalLinkValidator.ValidateAsync(ForPages(source, destination), 1, cancellationToken);
                await Assert.That(results).IsEmpty();
            },
            iter: Samples,
            threads: 1);

    /// <summary>Diagnostic keys remain distinct across query variants and large shared fragment prefixes.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RepeatedMissingFragmentsPreserveDistinctDiagnostics(CancellationToken cancellationToken) =>
        Gen.Select(Names, FragmentLengths).SampleAsync(
            async sample =>
            {
                var (name, length) = sample;
                var prefix = new string('x', length - 1);
                var first = $"{prefix}a";
                var second = $"{prefix}b";
                var source = Page(SourcePage, $"""
                    <a href="target.html#{first}">Cross-page</a>
                    <a href="./target.html?mode={name}#{first}">Same cross-page key</a>
                    <a href="target.html#{second}">Different cross-page key</a>
                    <a href="#{first}">Same-page</a>
                    <a href="?mode={name}#{first}">Same local key</a>
                    <a href="#{second}">Different local key</a>
                    """);
                var destination = Page(DestinationPage, string.Empty);
                var diagnostics = await InternalLinkValidator.ValidateAsync(ForPages(source, destination), 1, cancellationToken);
                HashSet<string> expected = [with(StringComparer.Ordinal),
                    $"Anchor '#{first}' on '{DestinationPage}' has no matching heading id.",
                    $"Anchor '#{second}' on '{DestinationPage}' has no matching heading id.",
                    $"Same-page anchor '#{first}' has no matching heading id.",
                    $"Same-page anchor '#{second}' has no matching heading id.",
                ];
                await Assert.That(diagnostics.Length).IsEqualTo(expected.Count);
                foreach (var diagnostic in diagnostics)
                {
                    await Assert.That(expected.Remove(diagnostic.Message.ToStringValue())).IsTrue();
                }
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);

    /// <summary>Absolute and relative spellings of a missing asset collapse to the same finding.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task AssetAliasesHaveOneCanonicalDiagnostic(CancellationToken cancellationToken) =>
        Names.SampleAsync(
            async name =>
            {
                var source = Page(SourcePage, $"""
                    <img src="../files/{name}.png?version=1">
                    <img src="/files/{name}.png#view">
                    <img src="/discard/../files/./{name}.png">
                    """);
                var results = await AssetReferenceValidator.ValidateAsync(ForPages(source), 1, cancellationToken);
                await Assert.That(results.Length).IsEqualTo(1);
                await Assert.That(results[0].Message.Value).Contains($"'files/{name}.png'");
            },
            iter: Samples,
            threads: 1);

    /// <summary>Compares the scanned inventory to the generated page contents.</summary>
    /// <param name="names">Names used to generate link targets.</param>
    /// <returns>Whether all categories match their generated targets.</returns>
    private static bool ScannedInventoryMatches(string[] names)
    {
        StringBuilder html = new();
        for (var i = 0; i < names.Length; i++)
        {
            var name = names[i];
            _ = html.Append($"<h2 id=\"heading-{i}\">Example</h2><a name=\"legacy-{i}\"></a>")
                .Append($"<a href=\"{name}.html#main\">Page</a><a href=\"https://example.test/{name}\">External</a>")
                .Append($"<a href=\"{name}.pdf\">PDF</a><img src=\"{name}.png\"><a href=\"mailto:skip@example.test\">Skip</a>");
        }

        var bytes = Encoding.UTF8.GetBytes(html.ToString());
        var page = ValidationCorpus.Scan("index.html"u8.ToArray(), bytes);
        var headings = LinkExtractor.ExtractHeadingIdRanges(bytes);
        if (headings.Length != names.Length || !HasExpectedCounts(page, names.Length))
        {
            return false;
        }

        for (var i = 0; i < names.Length; i++)
        {
            var name = names[i];
            if (Encoding.UTF8.GetString(page.InternalLinks[i]) != $"{name}.html#main"
                || Encoding.UTF8.GetString(page.ExternalLinks[i]) != $"https://example.test/{name}"
                || Encoding.UTF8.GetString(page.InternalAssets[i]) != $"{name}.pdf"
                || Encoding.UTF8.GetString(page.InternalAssets[names.Length + i]) != $"{name}.png"
                || Encoding.UTF8.GetString(headings[i].AsSpan(bytes)) != $"heading-{i}")
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks the number of links and anchors in each scanned category.</summary>
    /// <param name="page">The scanned page inventory.</param>
    /// <param name="count">Number of generated link groups.</param>
    /// <returns>Whether each group contributed exactly the expected records.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool HasExpectedCounts(PageLinks page, int count) =>
        page.InternalLinks.Length == count && page.ExternalLinks.Length == count
        && page.InternalAssets.Length == count * AssetsPerName
        && page.AnchorIds.Count == count && page.DeprecatedNameAnchors.Count == count;

    /// <summary>Scans one generated HTML page.</summary>
    /// <param name="path">Page path.</param>
    /// <param name="html">HTML text.</param>
    /// <returns>Page link inventory.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static PageLinks Page(string path, string html) =>
        ValidationCorpus.Scan(Encoding.UTF8.GetBytes(path), Encoding.UTF8.GetBytes(html));

    /// <summary>Builds a test site inventory.</summary>
    /// <param name="pages">Site page records.</param>
    /// <returns>Site link inventory.</returns>
    private static ValidationCorpus ForPages(params PageLinks[] pages)
    {
        Dictionary<byte[], PageLinks> keyed = [with(pages.Length, ByteArrayComparer.Instance)];
        foreach (var page in pages)
        {
            keyed.Add(page.PageUrl, page);
        }

        return ValidationCorpus.FromPages(keyed);
    }
}
