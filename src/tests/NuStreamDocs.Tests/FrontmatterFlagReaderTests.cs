// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Tests;

/// <summary>Behavior tests for <c>FrontmatterFlagReader</c>.</summary>
public class FrontmatterFlagReaderTests
{
    /// <summary>Number of generated frontmatter variants.</summary>
    private const int Samples = 256;

    /// <summary><c>draft: true</c> sets the Draft flag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DraftTrueSetsFlag() =>
        await Assert.That(Read("---\ndraft: true\n---\n")).IsEqualTo(PageFlags.Draft);

    /// <summary><c>draft: yes</c> also sets the Draft flag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DraftYesSetsFlag() =>
        await Assert.That(Read("---\ndraft: yes\n---\n")).IsEqualTo(PageFlags.Draft);

    /// <summary><c>not_in_nav: true</c> sets the NotInNav flag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NotInNavSetsFlag() =>
        await Assert.That(Read("---\nnot_in_nav: true\n---\n")).IsEqualTo(PageFlags.NotInNav);

    /// <summary><c>nav_exclude: true</c> is an accepted alias for <c>not_in_nav</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NavExcludeAliasSetsFlag() =>
        await Assert.That(Read("---\nnav_exclude: true\n---\n")).IsEqualTo(PageFlags.NotInNav);

    /// <summary>Both flags can co-exist.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BothFlagsCombine() =>
        await Assert.That(Read("---\ndraft: true\nnot_in_nav: true\n---\n"))
            .IsEqualTo(PageFlags.Draft | PageFlags.NotInNav);

    /// <summary>A non-truthy value yields no flag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FalseValueYieldsNothing() =>
        await Assert.That(Read("---\ndraft: false\nnot_in_nav: no\n---\n")).IsEqualTo(PageFlags.None);

    /// <summary>Source with no frontmatter yields no flags.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoFrontmatterIsNone() =>
        await Assert.That(Read("just body, no frontmatter")).IsEqualTo(PageFlags.None);

    /// <summary>Empty source yields no flags.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptySourceIsNone() =>
        await Assert.That(FrontmatterFlagReader.ReadFlags([])).IsEqualTo(PageFlags.None);

    /// <summary>Boolean flags depend on the frontmatter values, not the BOM, line endings, or body.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void FlagsMatchGeneratedFrontmatterOnly() =>
        Gen.Select(Gen.Bool, Gen.Bool, Gen.Bool, Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (draft, hidden, alternateKey, useCrLf, haveBom) = sample;
                    var expected = (draft ? PageFlags.Draft : PageFlags.None)
                        | (hidden ? PageFlags.NotInNav : PageFlags.None);
                    var source = string.Join(
                        useCrLf ? "\r\n" : "\n",
                        haveBom ? "\uFEFF---" : "---",
                        "title: not a flag",
                        $"draft:\t{(draft ? "yes" : "no")} ",
                        $"{(alternateKey ? "nav_exclude" : "not_in_nav")}: {(hidden ? "true" : "false")}",
                        "---",
                        "draft: true",
                        "not_in_nav: true");

                    return Read(source) == expected;
                },
                iter: Samples);

    /// <summary>Read(path) reads from disk and returns the same flags.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadPathRoundtrips()
    {
        var path = Path.Combine(Path.GetTempPath(), $"smkd-flag-{Guid.NewGuid():N}.md");
        try
        {
            await File.WriteAllTextAsync(path, "---\ndraft: true\n---\nbody");
            await Assert.That(FrontmatterFlagReader.Read(path)).IsEqualTo(PageFlags.Draft);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Read(path) returns None when the file is missing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadMissingPathIsNone() =>
        await Assert.That(FrontmatterFlagReader.Read($"/nonexistent/{Guid.NewGuid():N}.md"))
            .IsEqualTo(PageFlags.None);

    /// <summary>A missing or empty file within a real directory returns no page flags.</summary>
    /// <param name="createEmpty">Whether to create the zero-byte input.</param>
    /// <param name="cancellationToken">Cancellation for the fixture write.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ReadMissingOrEmptyFileIsNone(bool createEmpty, CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory("smkd-flag-");
        var file = Path.Join(directory.FullName, "page.md");
        try
        {
            if (createEmpty)
            {
                await File.WriteAllBytesAsync(file, ReadOnlyMemory<byte>.Empty, cancellationToken);
            }

            await Assert.That(FrontmatterFlagReader.Read(file)).IsEqualTo(PageFlags.None);
        }
        finally
        {
            File.Delete(file);
            directory.Delete();
        }
    }

    /// <summary>Read(path) rejects null/empty.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadPathRejectsEmpty()
    {
        var ex = Assert.Throws<ArgumentException>(static () => FrontmatterFlagReader.Read(string.Empty));
        await Assert.That(ex).IsNotNull();
    }

    /// <summary>An opening delimiter must be followed by a line ending.</summary>
    /// <param name="source">Incomplete or invalid frontmatter opener.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("---")]
    [Arguments("---only opener")]
    public async Task UnclosedFrontmatterIsNone(string source) =>
        await Assert.That(Read(source)).IsEqualTo(PageFlags.None);

    /// <summary>Encodes <paramref name="source"/> as UTF-8 and reads the flags.</summary>
    /// <param name="source">Markdown source.</param>
    /// <returns>Detected flags.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static PageFlags Read(string source) =>
        FrontmatterFlagReader.ReadFlags(Encoding.UTF8.GetBytes(source));
}
