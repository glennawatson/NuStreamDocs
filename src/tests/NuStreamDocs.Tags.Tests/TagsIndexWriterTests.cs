// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Tags.Tests;

/// <summary>Branch-coverage tests for TagsIndexWriter.</summary>
public class TagsIndexWriterTests
{
    /// <summary>Rendered URL of the introductory guide fixture.</summary>
    private const string IntroUrl = "guide/intro.html";

    /// <summary>Empty input yields no files.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyEntriesNoFiles()
    {
        using ScratchDir temp = new();
        TagsIndexWriter.Write(temp.Root, TagsOptions.Default, []);
        await Assert.That(Directory.Exists(Path.Combine(temp.Root, "tags"))).IsFalse();
    }

    /// <summary>FromRelativePath handles md (flat + directory), non-md, empty, and backslashes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RelativePathToUrlPathBranches()
    {
        await Assert.That(Encoding.UTF8.GetString(Utf8MarkdownUrl.FromRelativePath("guide/intro.md", false)))
            .IsEqualTo(IntroUrl);
        await Assert.That(Encoding.UTF8.GetString(Utf8MarkdownUrl.FromRelativePath("guide/intro.MD", false)))
            .IsEqualTo(IntroUrl);
        await Assert.That(Encoding.UTF8.GetString(Utf8MarkdownUrl.FromRelativePath("guide/intro.md", true)))
            .IsEqualTo("guide/intro/");
        await Assert.That(Encoding.UTF8.GetString(Utf8MarkdownUrl.FromRelativePath("guide/index.md", true)))
            .IsEqualTo("guide/");
        await Assert.That(Encoding.UTF8.GetString(Utf8MarkdownUrl.FromRelativePath("index.md", true))).IsEqualTo("./");
        await Assert.That(Encoding.UTF8.GetString(Utf8MarkdownUrl.FromRelativePath("guide/intro.txt", false)))
            .IsEqualTo("guide/intro.txt");
        await Assert.That(Encoding.UTF8.GetString(Utf8MarkdownUrl.FromRelativePath("a\\b.md", false)))
            .IsEqualTo("a/b.html");
        await Assert.That(Utf8MarkdownUrl.FromRelativePath(string.Empty, false).Length).IsEqualTo(0);
    }

    /// <summary>Write produces an index page and per-tag pages with HTML-escaped content.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WriteEmitsExpectedFiles()
    {
        using ScratchDir temp = new();
        TagEntry[] entries =
        [
            new(Bytes("Alpha & Beta"), Bytes(IntroUrl), Bytes("<Title>")),
            new(Bytes("Alpha & Beta"), Bytes("ref/api.html"), Bytes("API")),
            new(Bytes("gamma"), Bytes(IntroUrl), Bytes("<Title>"))
        ];
        TagsIndexWriter.Write(temp.Root, TagsOptions.Default, entries);
        var tagsDir = Path.Combine(temp.Root, "tags");
        await Assert.That(File.Exists(Path.Combine(tagsDir, "index.html"))).IsTrue();
        var alphaPath = Path.Combine(tagsDir, "alpha-beta.html");
        await Assert.That(File.Exists(alphaPath)).IsTrue();
        await Assert.That(File.Exists(Path.Combine(tagsDir, "gamma.html"))).IsTrue();

        var index = await File.ReadAllTextAsync(Path.Combine(tagsDir, "index.html"));
        await Assert.That(index).Contains("Alpha &amp; Beta");
        await Assert.That(index).Contains("(2)");

        var alpha = await File.ReadAllTextAsync(alphaPath);
        await Assert.That(alpha).Contains("&lt;Title&gt;");
    }

    /// <summary>A tag whose entire body slugifies to nothing falls back to "tag".</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SymbolOnlyTagSlug()
    {
        using ScratchDir temp = new();
        TagsIndexWriter.Write(temp.Root, TagsOptions.Default, [new(Bytes("***"), Bytes("p.html"), Bytes("P"))]);
        await Assert.That(File.Exists(Path.Combine(temp.Root, "tags", "tag.html"))).IsTrue();
    }

    /// <summary>Preserves ASCII letters and digits while coalescing surrounding punctuation.</summary>
    /// <param name="tag">Tag to turn into a slug.</param>
    /// <param name="slug">Expected file stem.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("", "tag")]
    [Arguments("/0:9@A[Z`a{z~", "0-9-a-z-a-z")]
    [Arguments("First 12-Part", "first-12-part")]
    public async Task SlugifyTag_AsciiBoundariesAndSeparators_WritesExpectedStem(string tag, string slug) =>
        await Assert.That(Encoding.UTF8.GetString(TagsCommon.SlugifyTag(Bytes(tag)))).IsEqualTo(slug);

    /// <summary>Preserves the complete slug when the tag exceeds the small scratch length.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SlugifyTag_LongTag_WritesEveryCharacter()
    {
        const int TagLength = 257;
        var slug = TagsCommon.SlugifyTag(Bytes(new('X', TagLength)));
        await Assert.That(Encoding.UTF8.GetString(slug)).IsEqualTo(new('x', TagLength));
    }

    /// <summary>UTF-8 encodes <paramref name="value"/> for the byte-shaped <see cref="TagEntry"/> ctor.</summary>
    /// <param name="value">Source text.</param>
    /// <returns>UTF-8 byte array.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);

    /// <summary>Disposable scratch directory.</summary>
    private sealed class ScratchDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchDir"/> class.</summary>
        public ScratchDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-tags-{Guid.NewGuid():N}");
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
