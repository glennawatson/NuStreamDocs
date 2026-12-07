// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using NuStreamDocs.Building;

namespace NuStreamDocs.Tests;

/// <summary>End-to-end tests that <c>PageDiscovery</c> honors <c>PathFilter</c>.</summary>
public class PageDiscoveryFilterTests
{
    /// <summary>Guide Directory used by the test cases.</summary>
    private const string GuideDirectory = "guide";

    /// <summary>Excluded paths never appear in the discovered stream.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DiscoveryHonorsExclude()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"smd-discovery-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
        try
        {
            _ = Directory.CreateDirectory(Path.Combine(root, "drafts"));
            _ = Directory.CreateDirectory(Path.Combine(root, GuideDirectory));
            await File.WriteAllTextAsync(Path.Combine(root, GuideDirectory, "intro.md"), "# Intro");
            await File.WriteAllTextAsync(Path.Combine(root, "drafts", "wip.md"), "# WIP");

            PathFilter filter = new([], ["drafts/**"]);
            List<string> hits = [];
            await foreach (var item in PageDiscovery.EnumerateAsync(root, filter, CancellationToken.None))
            {
                hits.Add(item.RelativePath);
            }

            await Assert.That(hits).Contains("guide/intro.md");
            await Assert.That(hits.Contains("drafts/wip.md")).IsFalse();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>Includes restrict the discovered stream to matching paths only.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DiscoveryHonorsInclude()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"smd-discovery-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
        try
        {
            _ = Directory.CreateDirectory(Path.Combine(root, GuideDirectory));
            _ = Directory.CreateDirectory(Path.Combine(root, "blog"));
            await File.WriteAllTextAsync(Path.Combine(root, GuideDirectory, "intro.md"), "# Intro");
            await File.WriteAllTextAsync(Path.Combine(root, "blog", "post.md"), "# Post");

            PathFilter filter = new(["guide/**/*.md"], []);
            List<string> hits = [];
            await foreach (var item in PageDiscovery.EnumerateAsync(root, filter, CancellationToken.None))
            {
                hits.Add(item.RelativePath);
            }

            await Assert.That(hits).Contains("guide/intro.md");
            await Assert.That(hits.Contains("blog/post.md")).IsFalse();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>A caller can stop iteration after the first page instead of reading the entire tree.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    public async Task DiscoveryCanStopAfterTheFirstPage(CancellationToken cancellationToken)
    {
        using var fixture = TempBuildFixture.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Input, "first.md"), "# First", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(fixture.Input, "second.md"), "# Second", cancellationToken);
        using var readerCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var pages = PageDiscovery.EnumerateAsync(fixture.Input, cancellationToken).GetAsyncEnumerator(readerCancellation.Token);

        await Assert.That(await pages.MoveNextAsync()).IsTrue();
        await Assert.That(pages.Current.RelativePath.Value is "first.md" or "second.md").IsTrue();
    }

    /// <summary>Cancellation between two pages is observed without waiting for another scheduler yield.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    public async Task CancellationStopsAnActiveWalk(CancellationToken cancellationToken)
    {
        const int pagesToRead = 19;
        using var fixture = TempBuildFixture.Create();
        for (var i = 0; i <= pagesToRead; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(fixture.Input, $"page-{i}.md"), "# Page", cancellationToken);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var pages = PageDiscovery.EnumerateAsync(fixture.Input, stop.Token).GetAsyncEnumerator(stop.Token);
        for (var i = 0; i < pagesToRead; i++)
        {
            await Assert.That(await pages.MoveNextAsync()).IsTrue();
        }

        await stop.CancelAsync();
        await Assert.That(() => pages.MoveNextAsync().AsTask()).Throws<OperationCanceledException>();
    }

    /// <summary>Discovering a missing root completes without yielding any pages.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    public async Task MissingRootYieldsNoPages(CancellationToken cancellationToken)
    {
        using var fixture = TempBuildFixture.Create();
        await using var pages = PageDiscovery.EnumerateAsync(fixture.Output, cancellationToken).GetAsyncEnumerator(cancellationToken);

        await Assert.That(await pages.MoveNextAsync()).IsFalse();
    }
}
