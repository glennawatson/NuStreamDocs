// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Tests;

/// <summary>End-to-end tests for the front-matter title peek used by the nav builders.</summary>
public class FrontmatterTitleReaderTests
{
    /// <summary>Lower-case <c>title:</c> resolves through the byte-shaped entry point.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsLowerCaseTitle()
    {
        using var fixture = await TempFile.WriteAsync("---\ntitle: Hello\n---\n# Body\n");
        await Assert.That(ReadString(fixture.Path)).IsEqualTo("Hello");
        var bytes = FrontmatterTitleReader.ReadBytes((FilePath)fixture.Path);
        await Assert.That(bytes is not null && bytes.AsSpan().SequenceEqual("Hello"u8)).IsTrue();
    }

    /// <summary>A UTF-8 byte-order mark before the opening delimiter does not hide the metadata.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsBothFieldsFromUtf8WithBom()
    {
        using var fixture = await TempFile.WriteAsync("\uFEFF---\r\ntitle: Visible\r\norder: 2\r\n---\r\n");

        await Assert.That(ReadString(fixture.Path)).IsEqualTo("Visible");
        await Assert.That(FrontmatterOrderReader.TryRead(fixture.Path, out _)).IsTrue();
    }

    /// <summary>Nested values do not take precedence over the page's top-level metadata.</summary>
    /// <param name="yaml">Frontmatter mapping containing both nested and root values.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("---\nmenu:\n  title: Nested\n  order: -1\ntitle: Visible\norder: 1\n---\n")]
    [Arguments("---\n# layout\n  menu:\n    title: Nested\n    order: -1\n  title: Visible\n  order: 1\n---\n")]
    public async Task ReadsRootValuesInsteadOfNestedValues(string yaml)
    {
        using var fixture = await TempFile.WriteAsync(yaml);

        await Assert.That(ReadString(fixture.Path)).IsEqualTo("Visible");
        await Assert.That(FrontmatterOrderReader.TryRead(fixture.Path, out var order)).IsTrue();
        await Assert.That(order).IsEqualTo(1);
    }

    /// <summary>Capitalised <c>Title:</c> (Wyam convention) is honoured when no lower-case key is present.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FallsBackToCapitalisedTitle()
    {
        using var fixture = await TempFile.WriteAsync("---\nTitle: Capitalised\n---\nbody");
        await Assert.That(ReadString(fixture.Path)).IsEqualTo("Capitalised");
    }

    /// <summary>Quoted titles are stripped of their surrounding YAML quotes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StripsYamlQuotes()
    {
        using var doubleQuoted = await TempFile.WriteAsync("---\ntitle: \"Quoted\"\n---\n");
        using var singleQuoted = await TempFile.WriteAsync("---\ntitle: 'Sing'\n---\n");
        await Assert.That(ReadString(doubleQuoted.Path)).IsEqualTo("Quoted");
        await Assert.That(ReadString(singleQuoted.Path)).IsEqualTo("Sing");
    }

    /// <summary>Files with no front-matter or no title key return null without throwing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReturnsNullWhenAbsent()
    {
        using var noFrontmatter = await TempFile.WriteAsync("# Body only");
        using var emptyTitle = await TempFile.WriteAsync("---\nlayout: page\n---\nbody");
        await Assert.That(ReadString(noFrontmatter.Path)).IsNull();
        await Assert.That(ReadString(emptyTitle.Path)).IsNull();
    }

    /// <summary>An empty file returns null and never throws.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReturnsNullForEmptyFile()
    {
        using var empty = await TempFile.WriteAsync(string.Empty);
        await Assert.That(ReadString(empty.Path)).IsNull();
        await Assert.That(FrontmatterTitleReader.ReadBytes((FilePath)empty.Path)).IsNull();
    }

    /// <summary>A missing path returns null without throwing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReturnsNullForMissingPath()
    {
        var missing = Path.Combine(
            Path.GetTempPath(),
            $"smkd-nofile-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
        await Assert.That(ReadString(missing)).IsNull();
        await Assert.That(FrontmatterTitleReader.ReadBytes((FilePath)missing)).IsNull();
    }

    /// <summary>Disk-backed title and order lookups tolerate a path that is a directory or no longer exists.</summary>
    /// <param name="useDirectory">Whether the unreadable path names a directory.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task NoPageMetadataWhenThePathCannotBeRead(bool useDirectory)
    {
        using var fixture = TempBuildFixture.Create();
        FilePath path = useDirectory ? fixture.Input : Path.Join(fixture.Input, "removed", "page.md");

        await Assert.That(FrontmatterTitleReader.ReadBytes(path)).IsNull();
        await Assert.That(FrontmatterOrderReader.TryRead(path, out var order)).IsFalse();
        await Assert.That(order).IsEqualTo(0);
    }

    /// <summary><see cref="FrontmatterTitleReader.ReadBytes"/> rejects empty paths.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyPathsThrow() =>
        await Assert.That(static () => FrontmatterTitleReader.ReadBytes((FilePath)string.Empty)).Throws<ArgumentException>();

    /// <summary>Helper that decodes the byte-shaped result for the test assertions.</summary>
    /// <param name="absolutePath">Absolute path to a markdown page.</param>
    /// <returns>The decoded title, or null when absent.</returns>
    private static string? ReadString(string absolutePath)
    {
        var bytes = FrontmatterTitleReader.ReadBytes((FilePath)absolutePath);
        return bytes is null ? null : Encoding.UTF8.GetString(bytes);
    }

    /// <summary>Disposable temp file with the supplied UTF-8 contents.</summary>
    private sealed class TempFile : IDisposable
    {
        /// <summary>UTF-8 encoder that does NOT prepend a byte-order mark — matches how mkdocs-style frontmatter is authored.</summary>
        private static readonly UTF8Encoding NoBom = new(false);

        /// <summary>Initializes a new instance of the <see cref="TempFile"/> class.</summary>
        /// <param name="path">Absolute path to the file.</param>
        private TempFile(string path) => Path = path;

        /// <summary>Gets the absolute path to the file.</summary>
        public string Path { get; }

        /// <summary>Writes <paramref name="contents"/> to a fresh temp file and returns a fixture wrapping it.</summary>
        /// <param name="contents">UTF-8 contents.</param>
        /// <returns>The fixture; caller disposes.</returns>
        public static async Task<TempFile> WriteAsync(string contents)
        {
            var dir = System.IO.Path.Combine(AppContext.BaseDirectory, "smkd-fmt-tests");
            _ = Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, $"{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}.md");

            // Explicit no-BOM UTF-8 — Encoding.UTF8 prepends a 3-byte BOM that prod files don't have.
            await File.WriteAllTextAsync(path, contents, NoBom).ConfigureAwait(false);
            return new(path);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                if (File.Exists(Path))
                {
                    File.Delete(Path);
                }
            }
            catch (IOException)
            {
                // best-effort cleanup
            }
        }
    }
}
