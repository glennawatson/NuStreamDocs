// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.LinkValidator.Tests;

/// <summary>End-to-end tests for the corpus + internal validator.</summary>
public class InternalLinkValidatorTests
{
    /// <summary>Index File Name used by the test cases.</summary>
    private const string IndexFileName = "index.html";

    /// <summary>Parallelism used by the test cases.</summary>
    private const int Parallelism = 4;

    /// <summary>A clean site produces no diagnostics.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CleanSiteProducesNoDiagnostics()
    {
        var dir = TempDir();
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(dir, IndexFileName),
                "<h1 id=\"top\">Hello</h1><a href=\"about.html\">About</a>");
            await File.WriteAllTextAsync(
                Path.Combine(dir, "about.html"),
                "<h1 id=\"about\">About</h1><a href=\"index.html#top\">Home</a>");

            var corpus = await ValidationCorpus.BuildAsync(dir, Parallelism, CancellationToken.None);
            var diags = await InternalLinkValidator.ValidateAsync(corpus, Parallelism, CancellationToken.None);

            await Assert.That(diags.Length).IsEqualTo(0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>A link to a missing page raises an error.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BrokenInternalLinkIsReported()
    {
        var dir = TempDir();
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(dir, IndexFileName),
                "<h1 id=\"top\">Hi</h1><a href=\"missing.html\">missing</a>");

            var corpus = await ValidationCorpus.BuildAsync(dir, Parallelism, CancellationToken.None);
            var diags = await InternalLinkValidator.ValidateAsync(corpus, Parallelism, CancellationToken.None);

            await Assert.That(diags.Length).IsEqualTo(1);
            await Assert.That(diags[0].Severity).IsEqualTo(LinkSeverity.Error);
            await Assert.That(diags[0].Link).IsEqualTo("missing.html");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>A page-local anchor that doesn't match any heading is reported.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BrokenSamePageAnchorIsReported()
    {
        var dir = TempDir();
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(dir, IndexFileName),
                "<h1 id=\"top\">Hi</h1><a href=\"#nope\">missing-anchor</a>");

            var corpus = await ValidationCorpus.BuildAsync(dir, Parallelism, CancellationToken.None);
            var diags = await InternalLinkValidator.ValidateAsync(corpus, Parallelism, CancellationToken.None);

            await Assert.That(diags.Length).IsEqualTo(1);
            await Assert.That(diags[0].Link).IsEqualTo("#nope");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>A cross-page anchor that doesn't match a target heading is reported.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BrokenCrossPageAnchorIsReported()
    {
        var dir = TempDir();
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(dir, IndexFileName),
                "<h1 id=\"top\">Hi</h1><a href=\"about.html#missing\">x</a>");
            await File.WriteAllTextAsync(
                Path.Combine(dir, "about.html"),
                "<h1 id=\"about\">About</h1>");

            var corpus = await ValidationCorpus.BuildAsync(dir, Parallelism, CancellationToken.None);
            var diags = await InternalLinkValidator.ValidateAsync(corpus, Parallelism, CancellationToken.None);

            await Assert.That(diags.Length).IsEqualTo(1);
            await Assert.That(diags[0].Link).IsEqualTo("about.html#missing");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>Relative <c>../</c> traversal resolves correctly.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RelativeTraversalResolves()
    {
        var dir = TempDir();
        try
        {
            _ = Directory.CreateDirectory(Path.Combine(dir, "guide"));
            await File.WriteAllTextAsync(
                Path.Combine(dir, "guide", "intro.html"),
                "<a href=\"../index.html\">home</a>");
            await File.WriteAllTextAsync(
                Path.Combine(dir, IndexFileName),
                "<h1 id=\"top\">Home</h1>");

            var corpus = await ValidationCorpus.BuildAsync(dir, Parallelism, CancellationToken.None);
            var diags = await InternalLinkValidator.ValidateAsync(corpus, Parallelism, CancellationToken.None);

            await Assert.That(diags.Length).IsEqualTo(0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>A fragment satisfied only by an obsolete <c>&lt;a name&gt;</c> raises the deprecation diagnostic instead of the generic missing-id message.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DeprecatedNameAnchorRaisesGuidanceDiagnostic()
    {
        var dir = TempDir();
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(dir, IndexFileName),
                "<h2>Intro <a name=\"introduction\"></a></h2><a href=\"#introduction\">go</a>");

            var corpus = await ValidationCorpus.BuildAsync(dir, Parallelism, CancellationToken.None);
            var diags = await InternalLinkValidator.ValidateAsync(corpus, Parallelism, CancellationToken.None);

            await Assert.That(diags.Length).IsEqualTo(1);
            await Assert.That(diags[0].Severity).IsEqualTo(LinkSeverity.Error);
            var message = diags[0].Message.Value ?? string.Empty;
            await Assert.That(message).Contains("obsolete HTML4");
            await Assert.That(message).Contains("introduction");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>Each canonical missing target, missing anchor, and obsolete anchor emits one finding per source page.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RepeatedCanonicalTargetsReportOnce(CancellationToken cancellationToken)
    {
        const int ExpectedFindings = 6;
        var source = ValidationCorpus.Scan("guide/index.html"u8.ToArray(), """
            <a name="legacy"></a>
            <a href="a//broken.html">bad</a><a href="a//broken.html">duplicate</a>
            <a href="missing.html">missing</a><a href="./missing.html">duplicate</a>
            <a href="#nil">missing</a><a href="#nil">duplicate</a>
            <a href="target.html#nil">missing</a><a href="./target.html#nil">duplicate</a>
            <a href="target.html#legacy">obsolete</a><a href="./target.html#legacy">duplicate</a>
            <a href="#legacy">obsolete</a><a href="#legacy">duplicate</a>
            <a href="#">same page</a><a href="./.">same directory</a>
            <a href="/manual/index.html#known">absolute</a>
            """u8);
        source = source with { InternalLinks = [.. source.InternalLinks, []] };
        var target = ValidationCorpus.Scan("guide/target.html"u8.ToArray(), "<a name=\"legacy\"></a>"u8);
        var manual = ValidationCorpus.Scan("manual/index.html"u8.ToArray(), "<h2 id=\"known\">Known</h2>"u8);
        var diagnostics = await ValidatePagesAsync(cancellationToken, source, target, manual);
        HashSet<UrlPath> reported = [with(ExpectedFindings)];
        foreach (var diagnostic in diagnostics)
        {
            _ = reported.Add(diagnostic.Link);
        }

        await Assert.That(diagnostics.Length).IsEqualTo(ExpectedFindings);
        await Assert.That(reported.Count).IsEqualTo(ExpectedFindings);
        await Assert.That(Array.Exists(diagnostics, static diagnostic => diagnostic.Message.Value?.Contains("Malformed href", StringComparison.Ordinal) == true))
            .IsTrue();
    }

    /// <summary>Large joined paths and many dot segments resolve without changing canonical targets.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task LongPathsResolveTheSameAsShortAliases(CancellationToken cancellationToken)
    {
        const int OverflowLength = 1200;
        const int ManySegments = 80;
        var longSegment = new string('x', OverflowLength);
        var nested = string.Concat(Enumerable.Repeat("chapter/", ManySegments)) + IndexFileName;
        var source = ValidationCorpus.Scan("index.html"u8.ToArray(), []) with
        {
            InternalLinks = [
                Encoding.UTF8.GetBytes($"/{longSegment}/{IndexFileName}"),
                Encoding.UTF8.GetBytes($"{longSegment}/{IndexFileName}"),
                Encoding.UTF8.GetBytes($"folder/{longSegment}/../../{IndexFileName}"),
                Encoding.UTF8.GetBytes($"../.././{nested}"),
                "/"u8.ToArray(),
                "./../"u8.ToArray(),
            ],
        };
        var longTarget = ValidationCorpus.Scan(Encoding.UTF8.GetBytes($"{longSegment}/{IndexFileName}"), []);
        var manySegmentsTarget = ValidationCorpus.Scan(Encoding.UTF8.GetBytes(nested), []);
        var nestedSource = ValidationCorpus.Scan("guide/index.html"u8.ToArray(), []) with { InternalLinks = [Encoding.UTF8.GetBytes($"../{longSegment}/{IndexFileName}")] };
        var diagnostics = await ValidatePagesAsync(cancellationToken, source, longTarget, manySegmentsTarget, nestedSource);
        await Assert.That(diagnostics).IsEmpty();
    }

    /// <summary>Only slashes in the path can make the shape invalid.</summary>
    /// <param name="href">Href to inspect without a network request.</param>
    /// <param name="valid">Whether it has no path-shape diagnostic.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("", true)]
    [Arguments("https://example.test", true)]
    [Arguments("https://example.test/a//b", false)]
    [Arguments("../..//api/page.html", false)]
    [Arguments("about.html?next=folder//page#summary", true)]
    [Arguments("about.html#folder//summary", true)]
    public async Task InspectsOnlyThePathForMalformedSlashes(string href, bool valid)
    {
        var message = MalformedLinkDetector.Inspect(Encoding.UTF8.GetBytes(href));
        await Assert.That(message.IsEmpty).IsEqualTo(valid);
    }

    /// <summary>Validates the links of an in-memory site.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <param name="pages">Site pages.</param>
    /// <returns>The diagnostics.</returns>
    private static Task<LinkDiagnostic[]> ValidatePagesAsync(CancellationToken cancellationToken, params PageLinks[] pages)
    {
        Dictionary<byte[], PageLinks> keyed = [with(pages.Length, ByteArrayComparer.Instance)];
        foreach (var page in pages)
        {
            keyed.Add(page.PageUrl, page);
        }

        return InternalLinkValidator.ValidateAsync(ValidationCorpus.FromPages(keyed), Parallelism, cancellationToken);
    }

    /// <summary>Builds a unique temp directory for one test.</summary>
    /// <returns>Absolute path.</returns>
    private static string TempDir()
    {
        var dir = Path.Combine(
            Path.GetTempPath(),
            $"smd-linkval-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
        _ = Directory.CreateDirectory(dir);
        return dir;
    }
}
