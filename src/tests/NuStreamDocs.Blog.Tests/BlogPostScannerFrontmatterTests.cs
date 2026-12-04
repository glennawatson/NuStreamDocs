// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Blog.Common;

namespace NuStreamDocs.Blog.Tests;

/// <summary>Parameterized frontmatter combinations for BlogPostScanner.</summary>
public class BlogPostScannerFrontmatterTests
{
    /// <summary>Each title shape (inline, quoted, with-symbols) flows through to BlogPost.Title.</summary>
    /// <param name="titleField">Frontmatter title line.</param>
    /// <param name="expected">Expected BlogPost.Title.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("title: Hello", "Hello")]
    [Arguments("title: With Spaces And Words", "With Spaces And Words")]
    [Arguments("title: With-symbol!", "With-symbol!")]
    [Arguments("title: 'Release: Café #5'", "Release: Café #5")]
    [Arguments("title: \"Release: Cafe #6\"", "Release: Cafe #6")]
    public async Task TitleShapes(string titleField, string expected)
    {
        using ScratchDir temp = new();
        await File.WriteAllTextAsync(
            Path.Combine(temp.Root, "2026-04-01-slug.md"),
            $"---\n{titleField}\n---\nbody\n");
        var posts = BlogPostScanner.Scan(temp.Root, temp.Root);
        await Assert.That(Encoding.UTF8.GetString(posts[0].Title)).IsEqualTo(expected);
    }

    /// <summary>Author field shapes round-trip through BlogPost.Author.</summary>
    /// <param name="authorField">Frontmatter author line.</param>
    /// <param name="expected">Expected BlogPost.Author.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("author: Alice", "Alice")]
    [Arguments("author: Alice Bob", "Alice Bob")]
    [Arguments("author: A.B.", "A.B.")]
    public async Task AuthorShapes(string authorField, string expected)
    {
        using ScratchDir temp = new();
        await File.WriteAllTextAsync(
            Path.Combine(temp.Root, "2026-04-02-slug.md"),
            $"---\n{authorField}\n---\nbody\n");
        var posts = BlogPostScanner.Scan(temp.Root, temp.Root);
        await Assert.That(Encoding.UTF8.GetString(posts[0].Author)).IsEqualTo(expected);
    }

    /// <summary>Tags list shapes parse into Tags array.</summary>
    /// <param name="tagsField">Frontmatter tags definition.</param>
    /// <param name="expectedCount">Expected tag count.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("tags: [a]", 1)]
    [Arguments("tags: [a, b]", 2)]
    [Arguments("tags: [a, b, c]", 3)]
    public async Task TagsListShapes(string tagsField, int expectedCount)
    {
        using ScratchDir temp = new();
        await File.WriteAllTextAsync(
            Path.Combine(temp.Root, "2026-04-03-slug.md"),
            $"---\n{tagsField}\n---\nbody\n");
        var posts = BlogPostScanner.Scan(temp.Root, temp.Root);
        await Assert.That(posts[0].Tags.Length).IsEqualTo(expectedCount);
    }

    /// <summary>Preserves UTF-8 filename text in the slug, fallback title and URL while stripping the source BOM.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnicodeFilenameAndBomSource()
    {
        const string name = "2026-04-04-café-setup.md";
        using ScratchDir temp = new();
        await File.WriteAllBytesAsync(Path.Combine(temp.Root, name), [.. Encoding.UTF8.Preamble, .. "---\nauthor: Ada\n---\nPremière ligne"u8]);

        var posts = BlogPostScanner.Scan(temp.Root, temp.Root);
        await Assert.That(posts.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(posts[0].Slug).Normalize()).IsEqualTo("café-setup");
        await Assert.That(Encoding.UTF8.GetString(posts[0].Title).Normalize()).IsEqualTo("Café Setup");
        await Assert.That(Encoding.UTF8.GetString(posts[0].RelativeUrlUtf8).Normalize()).IsEqualTo(name);
        await Assert.That(Encoding.UTF8.GetString(posts[0].Author)).IsEqualTo("Ada");
        await Assert.That(Encoding.UTF8.GetString(posts[0].Excerpt)).IsEqualTo("Première ligne");
    }

    /// <summary>Empty reads and unusual filename words retain valid fallback titles without inventing excerpts.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyBodiesAndFallbackTitleBoundaries()
    {
        const int ExpectedPostCount = 2;
        using ScratchDir temp = new();
        await File.WriteAllBytesAsync(Path.Combine(temp.Root, "2026-04-06----.md"), []);
        await File.WriteAllBytesAsync(Path.Combine(temp.Root, "2026-04-05-2nd-桜.md"), [.. "---\nTags: \n---"u8]);
        var posts = BlogPostScanner.Scan(temp.Root, temp.Root);

        await Assert.That(posts.Length).IsEqualTo(ExpectedPostCount);
        await Assert.That(posts[0].Title).IsEmpty();
        await Assert.That(posts[0].Excerpt).IsEmpty();
        await Assert.That(Encoding.UTF8.GetString(posts[1].Title)).IsEqualTo("2nd 桜");
        await Assert.That(posts[1].Excerpt).IsEmpty();
        await Assert.That(posts[1].Tags).IsEmpty();
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class ScratchDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchDir"/> class.</summary>
        public ScratchDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-bpf-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path of the scratch root.</summary>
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
