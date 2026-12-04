// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Logging;

namespace NuStreamDocs.Tests;

/// <summary>Checks discovery, filtering, output routing, and cleanup across generated path and ownership combinations.</summary>
public class DiscoveryOutputPolicyFuzzTests
{
    /// <summary>Seed shared by both test targets.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Maximum length of a generated filename suffix.</summary>
    private const int MaxSuffix = 16;

    /// <summary>Trial count for pure path logic.</summary>
    private const int PathTrials = 128;

    /// <summary>Trial count for temporary-file properties.</summary>
    private const int DiskTrials = 32;

    /// <summary>Name of the generated directory searched by the rules.</summary>
    private const string Guide = "guide";

    /// <summary>Contents that identify the original generated output.</summary>
    private const string OriginalOutput = "Generated output";

    /// <summary>Gets the portable alphabet for generated filename suffixes.</summary>
    private static Gen<string> Names => Gen.String[Gen.Char.AlphaNumeric, 1, MaxSuffix];

    /// <summary>Checks that includes and nested excludes combine without matching unrelated or case-mismatched folders.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void GlobRules_DeclaredFolders_RespectIncludeExcludeAndCase() =>
        Gen.Select(Names, Gen.Bool, Gen.Bool, Gen.Bool).Sample(
            static (name, inside, excluded, nested) =>
            {
                PathFilter filter = new(["guide/**/*.md"], ["**/private-*.md"]);
                var folder = inside ? Guide : "Guide";
                var directory = nested ? $"{folder}/sub" : folder;
                return filter.Matches($"{directory}/{(excluded ? "private" : "page")}-{name}.md") == (inside && !excluded);
            },
            seed: Seed,
            iter: PathTrials,
            threads: 1);

    /// <summary>Checks that only Markdown extensions change and an index page is never nested again.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OutputPaths_GeneratedNames_UseTheExpectedFlatAndDirectoryRules() =>
        Gen.Select(Names, Gen.Bool, Gen.Bool, Gen.Bool).Sample(
            static (name, nested, index, markdown) =>
            {
                DirectoryPath root = "output";
                var prefix = nested ? "guide/" : string.Empty;
                var stem = index ? "INDEX" : $"page-{name}";
                var source = $"{prefix}{stem}{(markdown ? ".MD" : ".css")}";
                var flat = markdown ? $"{prefix}{stem}.html" : source;
                var directory = markdown ? $"{prefix}{(index ? string.Empty : $"{stem}/")}index.html" : source;
                return OutputPathBuilder.ForFlatUrls(root, source).Replace('\\', '/').Value == $"output/{flat}"
                    && OutputPathBuilder.ForDirectoryUrls(root, source).Replace('\\', '/').Value == $"output/{directory}";
            },
            seed: Seed,
            iter: PathTrials,
            threads: 1);

    /// <summary>Checks forward-slash output, filtered paths, and page flags in real directory discovery.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>A task representing the asynchronous property.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task Discovery_GeneratedPageAndDraftFlag_MatchesRelativePathAndFilter(CancellationToken cancellationToken) =>
        Gen.Select(Names, Gen.Bool).SampleAsync(
            async (name, draft) =>
            {
                using var fixture = TempBuildFixture.Create();
                var guide = Path.Combine(fixture.Input, Guide);
                _ = Directory.CreateDirectory(guide);
                var file = $"page-{name}.md";
                await File.WriteAllTextAsync(Path.Combine(guide, file), $"---\ndraft: {(draft ? "true" : "false")}\n---\n# Title\n", cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(fixture.Input, file), "# Excluded", cancellationToken);
                PathFilter filter = new([$"{Guide}/**"], []);
                var flags = draft ? PageFlags.Draft : PageFlags.None;
                List<PageWorkItem> hits = [];
                await foreach (var page in PageDiscovery.EnumerateAsync(fixture.Input, filter, cancellationToken))
                {
                    hits.Add(page);
                }

                await Assert.That(hits.Count).IsEqualTo(1);
                await Assert.That(hits[0].RelativePath.Value).IsEqualTo($"{Guide}/{file}");
                await Assert.That(hits[0].Flags).IsEqualTo(flags);
            },
            seed: Seed,
            iter: DiskTrials,
            threads: 1);

    /// <summary>Checks that cleanup removes only stale recorded output that no current page or source asset owns.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>A task representing the asynchronous property.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task Cleanup_GeneratedOwnership_KeepsCurrentPagesAndAuthoredAssets(CancellationToken cancellationToken) =>
        Gen.Select(Names, Gen.Bool, Gen.Bool, Gen.Bool).SampleAsync(
            async (name, nested, retained, authored) =>
            {
                using var fixture = TempBuildFixture.Create();
                var file = $"page-{name}.html";
                FilePath relative = nested ? $"{Guide}/{file}" : file;
                DirectoryPath outputRoot = fixture.Output;
                DirectoryPath inputRoot = fixture.Input;
                var output = outputRoot.File(relative);
                _ = Directory.CreateDirectory(output.Directory);
                await File.WriteAllTextAsync(output, OriginalOutput, cancellationToken);
                if (authored)
                {
                    var source = inputRoot.File(relative);
                    _ = Directory.CreateDirectory(source.Directory);
                    await File.WriteAllTextAsync(source, "Authored content", cancellationToken);
                }

                var comparer = new PageOutputRegistry(outputRoot).Comparer;
                var shell = new BuildPhaseShell(inputRoot, outputRoot, BuildPipelineOptions.Default, new PluginTimingTable(), NullLogger.Instance);
                BuildOutputCleanup.RemoveObsolete([relative], retained ? [relative] : [], comparer, shell);

                await Assert.That(File.Exists(output)).IsEqualTo(retained || authored);
                if (retained || authored)
                {
                    await Assert.That(await File.ReadAllTextAsync(output, cancellationToken)).IsEqualTo(OriginalOutput);
                }
            },
            seed: Seed,
            iter: DiskTrials,
            threads: 1);
}
