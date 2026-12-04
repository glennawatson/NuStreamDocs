// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using NuStreamDocs.Building;

namespace NuStreamDocs.Tests;

/// <summary>Behavior tests for <c>PathFilter</c>.</summary>
public class PathFilterTests
{
    /// <summary>Guide Intro Path used by the test cases.</summary>
    private const string GuideIntroPath = "guide/intro.md";

    /// <summary>Path below the excluded drafts directory.</summary>
    private const string DraftPath = "drafts/wip.md";

    /// <summary>The in-memory glob matcher and the enumeration path agree on generated file names.</summary>
    /// <param name="cancellationToken">Cancellation for generating files and patterns.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EnumeratedPathsMatchTheGlobModel(CancellationToken cancellationToken) =>
        Gen.Select(
                Gen.OneOf("icons", "Icons", "icons-old", "icons.v2", ".icons", "photos"),
                Gen.OneOf("icons/**", "icons.v2/**", "icons/**/*.svg", "*", "/**"),
                Gen.OneOf("icons", "star.svg", "資料.png", "draft.svg"),
                Gen.Int[0, 2],
                Gen.Bool)
            .Sample(
                (folder, include, name, depth, excludeDraft) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var filter = new PathFilter([include], excludeDraft ? ["**/draft.svg"] : []);
                    var path = depth switch
                    {
                        0 => name,
                        1 => $"{folder}/{name}",
                        _ => $"{folder}/nested/{name}",
                    };
                    var enumeratedPath = path.Replace('/', Path.DirectorySeparatorChar);

                    return filter.MatchesEnumeratedPath(enumeratedPath) == filter.Matches(path);
                },
                seed: "0000007mYRGG",
                iter: 512,
                threads: 1);

    /// <summary>The empty filter keeps everything and reports no rules.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmptyFilterKeepsEverything()
    {
        await Assert.That(PathFilter.Empty.HasRules).IsFalse();
        await Assert.That(PathFilter.Empty.Matches("anything/at/all.md")).IsTrue();
    }

    /// <summary>Excludes drop matching paths and keep the rest.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExcludeDropsMatches()
    {
        PathFilter filter = new([], ["drafts/**", "**/_partial.md"]);

        await Assert.That(filter.HasRules).IsTrue();
        await Assert.That(filter.Matches(GuideIntroPath)).IsTrue();
        await Assert.That(filter.Matches(DraftPath)).IsFalse();
        await Assert.That(filter.Matches("guide/_partial.md")).IsFalse();
    }

    /// <summary>When includes are configured, only matches survive.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IncludeRestrictsToMatches()
    {
        PathFilter filter = new(["guide/**/*.md"], []);

        await Assert.That(filter.Matches(GuideIntroPath)).IsTrue();
        await Assert.That(filter.Matches("guide/sub/page.md")).IsTrue();
        await Assert.That(filter.Matches("blog/post.md")).IsFalse();
    }

    /// <summary>Excludes win over includes when both match.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExcludeBeatsInclude()
    {
        PathFilter filter = new(["guide/**/*.md"], ["**/_partial.md"]);

        await Assert.That(filter.Matches(GuideIntroPath)).IsTrue();
        await Assert.That(filter.Matches("guide/_partial.md")).IsFalse();
    }

    /// <summary>Callers omitting includes still get a filter whose exclusions apply everywhere.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NullIncludesUsesTheSameDefaultAsEmptyIncludes()
    {
        PathFilter filter = new(null, ["drafts/**"]);

        await Assert.That(filter.HasRules).IsTrue();
        await Assert.That(filter.Matches(GuideIntroPath)).IsTrue();
        await Assert.That(filter.Matches(DraftPath)).IsFalse();
    }
}
