// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;

namespace NuStreamDocs.Metadata.Tests;

/// <summary>End-to-end tests for <c>MetadataCollector</c>.</summary>
public class MetadataCollectorTests
{
    /// <summary>Directory metadata filename.</summary>
    private const string MetadataFileName = "_meta.yml";

    /// <summary>Inherited author declaration.</summary>
    private const string RootAuthor = "author: Root\n";

    /// <summary>Page filename used at either directory level.</summary>
    private const string IntroFileName = "intro.md";

    /// <summary>Page heading for metadata inheritance scenarios.</summary>
    private const string IntroHeading = "# Intro";

    /// <summary>Nested directory for inheritance tests.</summary>
    private const string GuideDirectory = "guide";

    /// <summary>A directory <c>_meta.yml</c> applies to every page below.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DirectoryFileAppliesToEveryDescendant()
    {
        using var temp = TempTree.Create();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, MetadataFileName), RootAuthor);
        await File.WriteAllTextAsync(Path.Combine(temp.Root, IntroFileName), IntroHeading);
        var sub = Path.Combine(temp.Root, GuideDirectory);
        _ = Directory.CreateDirectory(sub);
        await File.WriteAllTextAsync(Path.Combine(sub, "advanced.md"), "# Advanced");

        var registry = MetadataCollector.Build(temp.Root, MetadataOptions.Default, CancellationToken.None);

        await Assert.That(BodyOf(registry, IntroFileName)).IsEqualTo(RootAuthor);
        await Assert.That(BodyOf(registry, "guide/advanced.md")).IsEqualTo(RootAuthor);
    }

    /// <summary>A nested <c>_meta.yml</c> overrides keys from ancestor files.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ClosestDirectoryWins()
    {
        using var temp = TempTree.Create();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, MetadataFileName), "author: Root\nlayout: default\n");
        var sub = Path.Combine(temp.Root, GuideDirectory);
        _ = Directory.CreateDirectory(sub);
        await File.WriteAllTextAsync(Path.Combine(sub, MetadataFileName), "author: Guide\n");
        await File.WriteAllTextAsync(Path.Combine(sub, IntroFileName), IntroHeading);

        var registry = MetadataCollector.Build(temp.Root, MetadataOptions.Default, CancellationToken.None);
        var body = BodyOf(registry, "guide/intro.md");

        await Assert.That(body.Contains("author: Guide", StringComparison.Ordinal)).IsTrue();
        await Assert.That(body.Contains("author: Root", StringComparison.Ordinal)).IsFalse();
        await Assert.That(body.Contains("layout: default", StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>Per-page sidecar files override directory-level keys.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SidecarOverridesDirectory()
    {
        using var temp = TempTree.Create();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, MetadataFileName), RootAuthor);
        await File.WriteAllTextAsync(Path.Combine(temp.Root, IntroFileName), IntroHeading);
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "intro.md.meta.yml"), "author: Sidecar\n");

        var registry = MetadataCollector.Build(temp.Root, MetadataOptions.Default, CancellationToken.None);
        var body = BodyOf(registry, IntroFileName);

        await Assert.That(body.Contains("author: Sidecar", StringComparison.Ordinal)).IsTrue();
        await Assert.That(body.Contains("author: Root", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Directories with no usable inherited keys do not activate the plugin.</summary>
    /// <param name="commentsOnly">Whether a directory metadata file contains only a comment.</param>
    /// <param name="cancellationToken">Cancellation for setup and metadata reads.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Build_NoUsableKeys_ReturnsEmptyRegistry(bool commentsOnly, CancellationToken cancellationToken)
    {
        using var temp = TempTree.Create();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, IntroFileName), IntroHeading, cancellationToken);
        if (commentsOnly)
        {
            await File.WriteAllTextAsync(Path.Combine(temp.Root, MetadataFileName), "# No inherited keys\n", cancellationToken);
        }

        var registry = MetadataCollector.Build(temp.Root, MetadataOptions.Default, cancellationToken);

        await Assert.That(registry).IsSameReferenceAs(MetadataRegistry.Empty);
        await Assert.That(BodyOf(registry, IntroFileName)).IsEmpty();
    }

    /// <summary>A docs root ending in a directory separator still passes root metadata to nested pages.</summary>
    /// <param name="cancellationToken">Cancellation for setup and metadata reads.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Build_RootWithTrailingSeparator_InheritsMetadata(CancellationToken cancellationToken)
    {
        using var temp = TempTree.Create();
        var child = Path.Combine(temp.Root, GuideDirectory);
        _ = Directory.CreateDirectory(child);
        await File.WriteAllTextAsync(Path.Combine(temp.Root, MetadataFileName), RootAuthor, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(child, IntroFileName), IntroHeading, cancellationToken);

        var registry = MetadataCollector.Build(temp.Root + Path.DirectorySeparatorChar, MetadataOptions.Default, cancellationToken);

        await Assert.That(BodyOf(registry, "guide/intro.md")).IsEqualTo(RootAuthor);
    }

    /// <summary>Returns a UTF-8 string view of the registry bytes for <paramref name="relativePath"/>.</summary>
    /// <param name="registry">Built registry.</param>
    /// <param name="relativePath">Page-relative path.</param>
    /// <returns>Decoded bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string BodyOf(MetadataRegistry registry, string relativePath) =>
        Encoding.UTF8.GetString(registry.ExtraFor(relativePath));
}
