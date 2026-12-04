// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using NuStreamDocs.Blog.Common;

namespace NuStreamDocs.Blog.Tests;

/// <summary>Branch-coverage tests for BlogPostScanner.Scan covering every filename and frontmatter shape.</summary>
public class BlogPostScannerBranchCoverageTests
{
    /// <summary>Missing posts directory returns an empty array.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MissingDirectoryReturnsEmpty()
    {
        var path = Path.Combine(Path.GetTempPath(), $"smkd-bps-{Guid.NewGuid():N}");
        await Assert.That(BlogPostScanner.Scan(path, path).Length).IsEqualTo(0);
    }

    /// <summary>Files without the YYYY-MM-DD prefix are skipped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IgnoresNonDateFilenames()
    {
        using ScratchDir temp = new();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "abc.md"), "no date");
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "2026X01-02-foo.md"), "broken");
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "2026-99-99-bad.md"), "invalid date");
        await Assert.That(BlogPostScanner.Scan(temp.Root, temp.Root).Length).IsEqualTo(0);
    }

    /// <summary>Posts with frontmatter title use it; posts without get humanized slug.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ScanProducesPosts()
    {
        const int ExpectedPostCount = 2;
        const int ExpectedTagCount = 2;
        using ScratchDir temp = new();
        await File.WriteAllTextAsync(
            Path.Combine(temp.Root, "2026-01-15-hello-world.md"),
            "---\ntitle: Custom Title\nauthor: Alice\ntags: [a, b]\npublished: 2026-01-20\n---\n\nFirst para.\n\nSecond para.\n");
        await File.WriteAllTextAsync(
            Path.Combine(temp.Root, "2026-02-10-no-frontmatter.md"),
            "Just a body, no frontmatter.\n");

        var posts = BlogPostScanner.Scan(temp.Root, temp.Root);
        await Assert.That(posts.Length).IsEqualTo(ExpectedPostCount);

        // Newest first: 2026-02-10 > 2026-01-20
        await Assert.That(posts[0].Slug.AsSpan().SequenceEqual("no-frontmatter"u8)).IsTrue();
        await Assert.That(posts[0].Title.AsSpan().SequenceEqual("No Frontmatter"u8)).IsTrue();
        await Assert.That(posts[1].Title.AsSpan().SequenceEqual("Custom Title"u8)).IsTrue();
        await Assert.That(posts[1].Author.AsSpan().SequenceEqual("Alice"u8)).IsTrue();
        await Assert.That(posts[1].Tags.Length).IsEqualTo(ExpectedTagCount);
    }

    /// <summary>Scans with different post counts return independently owned arrays in date order.</summary>
    /// <param name="count">Number of source posts.</param>
    /// <param name="cancellationToken">Cancels writes of the post fixtures.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(16)]
    [Arguments(17)]
    [Arguments(145)]
    public async Task ReturnsOwnedResultsAcrossCollectionBoundaries(int count, CancellationToken cancellationToken)
    {
        const int FirstYear = 2024;
        var firstDay = new DateOnly(FirstYear, 1, 1);
        using ScratchDir temp = new();
        for (var i = 0; i < count; i++)
        {
            var date = firstDay.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            await File.WriteAllTextAsync(Path.Combine(temp.Root, $"{date}-post.md"), "Post body", cancellationToken);
        }

        var firstScan = BlogPostScanner.Scan(temp.Root, temp.Root);
        var secondScan = BlogPostScanner.Scan(temp.Root, temp.Root);
        await Assert.That(firstScan.Length).IsEqualTo(count);
        await Assert.That(secondScan.Length).IsEqualTo(count);
        secondScan[0] = secondScan[^1];

        for (var i = 0; i < firstScan.Length; i++)
        {
            await Assert.That(firstScan[i].Published).IsEqualTo(firstDay.AddDays(count - i - 1));
        }
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class ScratchDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchDir"/> class.</summary>
        public ScratchDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-bps-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path of the scratch directory.</summary>
        public string Root { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (DirectoryNotFoundException)
            {
                // already gone
            }
        }
    }
}
