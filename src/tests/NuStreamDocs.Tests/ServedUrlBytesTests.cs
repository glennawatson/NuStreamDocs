// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using CsCheck;
using NuStreamDocs.Common;
using NuStreamDocs.Links;

namespace NuStreamDocs.Tests;

/// <summary>Tests conversion of source paths into flat and directory page URLs.</summary>
public class ServedUrlBytesTests
{
    /// <summary>Windows-style separators are normalized and index names are ASCII case-insensitive.</summary>
    /// <param name="source">Source-relative path.</param>
    /// <param name="directoryUrls">Whether the site serves directory URLs.</param>
    /// <param name="leadingSlash">Whether the URL should be rooted.</param>
    /// <param name="expected">Expected UTF-8 URL text.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("", true, true, "")]
    [Arguments("INDEX.MD", true, true, "/")]
    [Arguments("index.md", true, false, "")]
    [Arguments(".\\INDEX.md", true, true, "/./")]
    [Arguments("./", false, true, "/./")]
    [Arguments(".md", true, true, "//")]
    [Arguments(".md", false, false, ".html")]
    [Arguments("ドキュメント\\InDeX.Md", true, false, "ドキュメント/")]
    [Arguments("docs\\InDeX.Md", false, true, "/docs/InDeX.html")]
    [Arguments("docs\\INDeY.MD", true, false, "docs/INDeY/")]
    [Arguments("0ndex.MD", true, false, "0ndex/")]
    [Arguments("assets\\mark.svg", true, true, "/assets/mark.svg")]
    [Arguments("q", false, false, "q")]
    public async Task PathKindsUseTheirServedUrlShape(string source, bool directoryUrls, bool leadingSlash, string expected)
    {
        var result = ServedUrlBytes.FromPath(new(source), directoryUrls, leadingSlash);
        await Assert.That(Encoding.UTF8.GetString(result)).IsEqualTo(expected);
    }

    /// <summary>Malformed UTF-16 uses one replacement character per unpaired surrogate and preserves a valid pair.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task UnpairedSurrogatesUseUtf8Replacement()
    {
        FilePath source = "a\uD800\\\uDC00/👋.md";
        var result = ServedUrlBytes.FromPath(source, true, true);
        await Assert.That(result.AsSpan().SequenceEqual("/a�/�/👋/"u8)).IsTrue();
    }

    /// <summary>Expected routes are derived directly from the generated directory and file kind.</summary>
    /// <param name="cancellationToken">Cancellation for the generated cases.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task GeneratedUnicodePathsMatchTheirRouteShape(CancellationToken cancellationToken)
    {
        const int MaxStemLength = 128;
        const int Samples = 192;
        const string FlatPageExtension = ".html";
        var names = Gen.String[Gen.Char['α', 'ω'], 1, MaxStemLength];
        var folders = Gen.OneOf<(string Source, string Served)>(
            (string.Empty, string.Empty),
            ("chapters/", "chapters/"),
            ("docs\\άρθρα\\", "docs/άρθρα/"),
            ("notes\\指南/", "notes/指南/"));
        var files = Gen.OneOf<(bool Index, string SourceExtension, string FlatSuffix, string DirectorySuffix)>(
            (true, ".MD", FlatPageExtension, string.Empty),
            (false, ".md", FlatPageExtension, "/"),
            (false, ".mD", FlatPageExtension, "/"),
            (false, ".png", ".png", ".png"),
            (false, string.Empty, string.Empty, string.Empty));
        await Gen.Select(names, folders, files, Gen.Bool, Gen.Bool).SampleAsync(
            async (name, folder, file, directoryUrls, leadingSlash) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var stem = file.Index ? "InDeX" : name;
                FilePath input = folder.Source + stem + file.SourceExtension;
                var suffix = directoryUrls ? file.DirectorySuffix : file.FlatSuffix;
                var routeStem = directoryUrls && file.Index ? string.Empty : stem;
                var rootedPrefix = leadingSlash ? "/" : string.Empty;
                var expected = rootedPrefix + folder.Served + routeStem + suffix;
                var result = leadingSlash
                    ? ServedUrlBytes.FromPath(input, directoryUrls, true)
                    : ServedUrlBytes.FromPath(input, directoryUrls);

                await Assert.That(Encoding.UTF8.GetString(result)).IsEqualTo(expected);
            },
            iter: Samples);
    }
}
