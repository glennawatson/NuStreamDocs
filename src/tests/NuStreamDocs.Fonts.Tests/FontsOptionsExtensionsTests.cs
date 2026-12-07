// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.Fonts.Tests;

/// <summary>Coverage for <c>FontsOptionsExtensions</c>.</summary>
public class FontsOptionsExtensionsTests
{
    /// <summary>Expected normal weight in the fixture.</summary>
    private const int NormalWeight = 400;

    /// <summary>Expected bold weight in the fixture.</summary>
    private const int BoldWeight = 700;

    /// <summary>Expected number of default subsets.</summary>
    private const int ExpectedCount = 2;

    /// <summary><c>AddGoogleFont</c> (minimal) appends a face with sane defaults.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddGoogleFontMinimalDefaults()
    {
        var o = FontsOptions.Default.AddGoogleFont("Source Sans 3"u8, NormalWeight, BoldWeight);
        await Assert.That(o.Faces.Length).IsEqualTo(1);
        var f = o.Faces[0];
        await Assert.That(Encoding.UTF8.GetString(f.FamilyBytes)).IsEqualTo("Source Sans 3");
        await Assert.That(Encoding.UTF8.GetString(f.Id)).IsEqualTo("source-sans-3");
        await Assert.That(f.Provider).IsEqualTo(FontProviderKind.Google);
        await Assert.That(f.Weights.SequenceEqual([NormalWeight, BoldWeight])).IsTrue();
        await Assert.That(f.Styles.SequenceEqual([FontStyle.Normal])).IsTrue();
        await Assert.That(f.Subsets.Length).IsEqualTo(ExpectedCount);
        await Assert.That(f.Display).IsEqualTo(FontDisplay.Swap);
        await Assert.That(f.Preload).IsTrue();
    }

    /// <summary>An empty weights array falls back to weight 400.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddGoogleFontEmptyWeightsDefaultsTo400()
    {
        var o = FontsOptions.Default.AddGoogleFont("Inter"u8);
        await Assert.That(o.Faces[0].Weights.SequenceEqual([NormalWeight])).IsTrue();
    }

    /// <summary><c>AddFace</c> stores a fully specified face verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddFaceStoresVerbatim()
    {
        var face = new FontFace(
            [.. "jetbrains-mono"u8],
            [.. "JetBrains Mono"u8],
            FontProviderKind.Fontsource,
            [NormalWeight, BoldWeight],
            [FontStyle.Normal],
            [[.. "latin"u8]],
            FontDisplay.Optional,
            false,
            GenericFontFamily.Monospace,
            [],
            [[.. "--md-code-font"u8]]);
        var o = FontsOptions.Default.AddFace(face);
        var f = o.Faces[0];
        await Assert.That(f.Provider).IsEqualTo(FontProviderKind.Fontsource);
        await Assert.That(f.Display).IsEqualTo(FontDisplay.Optional);
        await Assert.That(f.Preload).IsFalse();
        await Assert.That(f.Fallback).IsEqualTo(GenericFontFamily.Monospace);
        await Assert.That(f.Subsets.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(f.ThemeVariables[0])).IsEqualTo("--md-code-font");
    }

    /// <summary><c>AddLocalFont</c> records the glob patterns and marks the provider local.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddLocalFontRecordsGlobs()
    {
        var o = FontsOptions.Default.AddLocalFont("MyFont"u8, "fonts/MyFont-*.woff2");
        var f = o.Faces[0];
        await Assert.That(f.Provider).IsEqualTo(FontProviderKind.Local);
        await Assert.That(f.LocalSrc.Length).IsEqualTo(1);
        await Assert.That(f.LocalSrc[0].Value).IsEqualTo("fonts/MyFont-*.woff2");
    }

    /// <summary>Global option setters round-trip; <c>ClearFaces</c> empties the list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GlobalSettersAndClear()
    {
        var o = FontsOptions.Default
            .AddGoogleFont("Inter"u8)
            .WithOffline(true)
            .WithOutputSubdirectory("assets/webfonts");
        await Assert.That(o.Offline).IsTrue();
        await Assert.That(o.OutputSubdirectory.Value).IsEqualTo("assets/webfonts");
        await Assert.That(o.ClearFaces().Faces.Length).IsEqualTo(0);
    }

    /// <summary>Face-scoped settings preserve prior faces and do not mutate the source options.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task UpdatesOnlyTheMostRecentlyAddedFace()
    {
        var source = FontsOptions.Default.AddFontsourceFont("First"u8).AddGoogleFont("Second"u8);
        var configured = source.WithoutPreload().WithDisplay(FontDisplay.Block).WithFallback(GenericFontFamily.Serif)
            .WithSubsets("cyrillic"u8.ToArray()).WithThemeVariables("--docs-font"u8.ToArray());

        await Assert.That(source.Faces[1].Preload).IsTrue();
        await Assert.That(configured.Faces[0]).IsEqualTo(source.Faces[0]);
        await Assert.That(configured.Faces[1].Preload).IsFalse();
        await Assert.That(configured.Faces[1].Display).IsEqualTo(FontDisplay.Block);
        await Assert.That(configured.Faces[1].Fallback).IsEqualTo(GenericFontFamily.Serif);
        await Assert.That(Encoding.UTF8.GetString(configured.Faces[1].Subsets[0])).IsEqualTo("cyrillic");
        await Assert.That(Encoding.UTF8.GetString(configured.Faces[1].ThemeVariables[0])).IsEqualTo("--docs-font");
        await Assert.That(configured.WithSubsets().Faces[1].Subsets.Length).IsEqualTo(ExpectedCount);
    }

    /// <summary>Face-scoped settings leave an empty options value unchanged.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task AnEmptyFaceListStaysEmpty()
    {
        var source = FontsOptions.Default.ClearFaces();
        await Assert.That(source.WithoutPreload().WithDisplay(FontDisplay.Optional).WithFallback(GenericFontFamily.Serif)
            .WithThemeVariables().WithSubsets().Faces).IsEmpty();
    }
}
