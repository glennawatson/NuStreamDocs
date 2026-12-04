// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Tests;

/// <summary>Behavior tests for <c>DirectoryPath</c> and <c>FilePath</c> primitives.</summary>
public class PathTypesTests
{
    /// <summary>Docs Directory used by the test cases.</summary>
    private const string DocsDirectory = "/docs";

    /// <summary>Guide Directory used by the test cases.</summary>
    private const string GuideDirectory = "guide";

    /// <summary>Intro File Name used by the test cases.</summary>
    private const string IntroFileName = "intro.md";

    /// <summary>Intro Path used by the test cases.</summary>
    private const string IntroPath = "/docs/intro.md";

    /// <summary>Extension used by the renamed file.</summary>
    private const string HtmlExtension = ".html";

    /// <summary>Default-constructed paths report empty.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultIsEmpty()
    {
        await Assert.That(default(DirectoryPath).IsEmpty).IsTrue();
        await Assert.That(default(FilePath).IsEmpty).IsTrue();
    }

    /// <summary>Combine and / operator both produce a child directory.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CombineProducesChildDirectory()
    {
        DirectoryPath root = new(DocsDirectory);
        await Assert.That((root / GuideDirectory).Value).IsEqualTo(Path.Combine(DocsDirectory, GuideDirectory));
    }

    /// <summary>The <see cref="DirectoryPath.File(string)"/> helper composes a file path.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FileHelperComposesFilePath()
    {
        DirectoryPath root = new(DocsDirectory);
        var page = root.File(IntroFileName);
        await Assert.That(page.Value).IsEqualTo(Path.Combine(DocsDirectory, IntroFileName));
        await Assert.That(page.FileName).IsEqualTo(IntroFileName);
        await Assert.That(page.FileNameWithoutExtension).IsEqualTo("intro");
        await Assert.That(page.Extension).IsEqualTo(".md");
    }

    /// <summary><see cref="FilePath.Directory"/> returns the parent.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FileDirectoryReturnsParent()
    {
        var pageValue = Path.Combine(DocsDirectory, GuideDirectory, IntroFileName);
        FilePath page = new(pageValue);
        await Assert.That(page.Directory.Value).IsEqualTo(Path.GetDirectoryName(pageValue));
    }

    /// <summary><see cref="FilePath.WithExtension(string)"/> swaps the file extension in place.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithExtensionRenamesFile()
    {
        FilePath page = new(IntroPath);
        var html = page.WithExtension(HtmlExtension);
        await Assert.That(html.Value).IsEqualTo(Path.ChangeExtension(IntroPath, HtmlExtension));
    }

    /// <summary>Implicit conversion to string lets path types feed BCL APIs unmodified.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ImplicitStringConversion()
    {
        DirectoryPath dir = new(DocsDirectory);
        await Assert.That((string)dir).IsEqualTo(DocsDirectory);

        FilePath file = new(IntroPath);
        await Assert.That((string)file).IsEqualTo(IntroPath);
    }

    /// <summary>Equality is value-based for both types.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ValueEqualityHolds()
    {
        await Assert.That(new DirectoryPath("/a")).IsEqualTo(new("/a"));
        await Assert.That(new FilePath("/a/b.md")).IsEqualTo(new("/a/b.md"));
    }

    /// <summary>Implicit conversion from <see cref="string"/> wraps the value so callers can pass string literals.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ImplicitFromStringWraps()
    {
        DirectoryPath dir = DocsDirectory;
        FilePath file = IntroPath;
        await Assert.That(dir.Value).IsEqualTo(DocsDirectory);
        await Assert.That(file.Value).IsEqualTo(IntroPath);
    }

    /// <summary>A null string converts to an empty path.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ImplicitFromNullStringIsEmpty()
    {
        DirectoryPath dir = (string?)null;
        FilePath file = (string?)null;
        await Assert.That(dir.IsEmpty).IsTrue();
        await Assert.That(file.IsEmpty).IsTrue();
    }

    /// <summary>UrlPath wraps and unwraps URL strings.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UrlPathWraps()
    {
        UrlPath relative = "/assets/extra/foo.css";
        UrlPath absolute = "https://example.com/foo.css";
        UrlPath protoRelative = "//cdn.example.com/foo.css";
        await Assert.That(relative.Value).IsEqualTo("/assets/extra/foo.css");
        await Assert.That((string)absolute).IsEqualTo("https://example.com/foo.css");
        await Assert.That(relative.IsAbsolute).IsFalse();
        await Assert.That(absolute.IsAbsolute).IsTrue();
        await Assert.That(protoRelative.IsAbsolute).IsTrue();
    }

    /// <summary>PathSegment wraps relative subdirectory references.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PathSegmentWraps()
    {
        PathSegment segment = "blog/posts";
        await Assert.That(segment.Value).IsEqualTo("blog/posts");
        await Assert.That(segment.IsEmpty).IsFalse();
    }

    /// <summary>GlobPattern wraps include/exclude glob strings.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GlobPatternWraps()
    {
        GlobPattern pattern = "**/*.md";
        await Assert.That(pattern.Value).IsEqualTo("**/*.md");
        await Assert.That(pattern.IsEmpty).IsFalse();
    }

    /// <summary>Unset path and diagnostic values convert to empty boundary text.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyModelsPreserveTheirBoundaryContracts()
    {
        FilePath absent = default;
        UrlPath url = default;
        PathSegment segment = default;
        GlobPattern pattern = default;
        await Assert.That(absent.FileName).IsEqualTo(string.Empty);
        await Assert.That(absent.Extension).IsEqualTo(string.Empty);
        await Assert.That(absent.Directory.IsEmpty).IsTrue();
        await Assert.That(FilePath.ToStringValue(absent)).IsEqualTo(string.Empty);
        await Assert.That(absent.ToString()).IsEqualTo(string.Empty);
        await Assert.That(absent.Replace('\\', '/').IsEmpty).IsTrue();
        await Assert.That(absent.WithExtension(HtmlExtension).IsEmpty).IsTrue();
        await Assert.That(UrlPath.ToStringValue(url)).IsEqualTo(string.Empty);
        await Assert.That(UrlPath.ToReadOnlySpan(url).IsEmpty).IsTrue();
        await Assert.That(PathSegment.ToStringValue(default)).IsEqualTo(string.Empty);
        await Assert.That(GlobPattern.ToStringValue(default)).IsEqualTo(string.Empty);
        await Assert.That(segment.ToString()).IsEqualTo(string.Empty);
        await Assert.That(pattern.ToString()).IsEqualTo(string.Empty);
        await Assert.That(PathSegment.ToStringValue((string?)null)).IsEqualTo(string.Empty);
        await Assert.That(GlobPattern.ToStringValue((string?)null)).IsEqualTo(string.Empty);
        await Assert.That(new PathSegment(GuideDirectory).ToString()).IsEqualTo(GuideDirectory);
        await Assert.That(new GlobPattern("*.md").ToString()).IsEqualTo("*.md");
        await Assert.That((string)DiagnosticMessage.None).IsEqualTo(string.Empty);
        await Assert.That(DiagnosticMessage.None.ToStringValue()).IsEqualTo(string.Empty);
        await Assert.That(DiagnosticMessage.FromString(IntroPath).ToString()).IsEqualTo(IntroPath);
    }

    /// <summary>Relative path wrappers return the input when either path has no value.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RelativePathsKeepInputsWithoutABaseOrTarget()
    {
        FilePath source = IntroPath;
        FilePath emptyFile = default;
        DirectoryPath emptyDirectory = default;
        DirectoryPath folder = DocsDirectory;
        await Assert.That(emptyDirectory.Relative(source)).IsEqualTo(source);
        await Assert.That(folder.Relative(emptyFile)).IsEqualTo(emptyFile);
        await Assert.That(folder.Relative(emptyDirectory)).IsEqualTo(emptyDirectory);
        await Assert.That(emptyDirectory.Relative(folder)).IsEqualTo(folder);
        await Assert.That(FilePath.FromString(IntroPath)).IsEqualTo(source);
        await Assert.That(FilePath.ToStringValue(source)).IsEqualTo(IntroPath);
        await Assert.That(source.AsSpan().SequenceEqual(IntroPath)).IsTrue();
        await Assert.That(FilePath.ToReadOnlySpan(source).SequenceEqual(IntroPath)).IsTrue();
        await Assert.That(FilePath.FromString(null).IsEmpty).IsTrue();
        var exception = Assert.Throws<ArgumentException>(() => folder.UrlJoin(default));
        await Assert.That(exception).IsNotNull();
        await Assert.That(folder.UrlJoin(GuideDirectory).Value).IsEqualTo($"{DocsDirectory}/{GuideDirectory}");
    }

    /// <summary>Opens file streams with raw bytes and strips the UTF-8 BOM when reading text bytes.</summary>
    /// <param name="cancellationToken">Cancellation for the stream write and read.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FilePathStreamsAndBomAwareReads(CancellationToken cancellationToken)
    {
        using var fixture = TempBuildFixture.Create();
        FilePath file = Path.Join(fixture.Input, IntroFileName);
        byte[] raw = [.. "\uFEFFhello"u8];
        await using (var writer = file.Create())
        {
            await writer.WriteAsync(raw, cancellationToken);
        }

        await using var reader = file.OpenRead();
        var actual = new byte[raw.Length];
        await reader.ReadExactlyAsync(actual, cancellationToken);
        var text = await file.ReadAllBytesAsync(cancellationToken);
        await Assert.That(actual.AsSpan().SequenceEqual(raw)).IsTrue();
        await Assert.That(text.AsSpan().SequenceEqual("hello"u8)).IsTrue();
    }

    /// <summary>Converts Windows separators without changing valid backslashes in Unix filenames.</summary>
    /// <param name="separator">Native directory separator.</param>
    /// <param name="expected">Expected normalized path.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments('/', "guide\\intro.md")]
    [Arguments('\\', "guide/intro.md")]
    public async Task RelativePathNormalizationFollowsNativeSeparator(char separator, string expected) =>
        await Assert.That(DirectoryPath.NormalizeRelativePath("guide\\intro.md", separator).ToStringValue()).IsEqualTo(expected);

    /// <summary>Uses the filesystem probe result to compare differently cased paths.</summary>
    /// <param name="matches">Whether an alternate spelling reaches the same file.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PathComparerFollowsFilesystemProbe(bool matches) =>
        await Assert.That(FileSystemPathComparison.ComparerForAlternateCase(matches).Equals("page", "PAGE")).IsEqualTo(matches);

    /// <summary><see cref="DirectoryPath.DeleteRecursive"/> clears read-only file attributes so Git object trees delete cleanly on Windows.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DeleteRecursive_ReadOnlyFilesAndEmptyDirectory_DeletesCleanly(CancellationToken cancellationToken)
    {
        var tempTree = Directory.CreateTempSubdirectory("nstd-delrec-");
        var lockedFile = Path.Combine(tempTree.FullName, "pack-obj");
        await File.WriteAllBytesAsync(lockedFile, "blob"u8.ToArray(), cancellationToken);
        File.SetAttributes(lockedFile, FileAttributes.ReadOnly);

        DirectoryPath treePath = new(tempTree.FullName);
        treePath.DeleteRecursive(true);
        await Assert.That(treePath.Exists()).IsFalse();

        var emptyDir = Directory.CreateTempSubdirectory("nstd-delempty-");
        DirectoryPath emptyPath = new(emptyDir.FullName);
        emptyPath.DeleteRecursive(false);
        await Assert.That(emptyPath.Exists()).IsFalse();
    }
}
