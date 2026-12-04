// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Config.MkDocs.Tests;

/// <summary>Behavior tests for <c>MkDocsConfigJsonParser</c>.</summary>
public class MkDocsConfigJsonParserTests
{
    /// <summary>Theme selected when no valid theme name is configured.</summary>
    private const string DefaultThemeName = "material";

    /// <summary>An empty object yields all defaults.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyObjectDefaults()
    {
        var config = MkDocsConfigJsonParser.FromJson("{}"u8);
        await Assert.That(config.SiteName).IsEqualTo(string.Empty);
        await Assert.That(config.SiteUrl).IsNull();
        await Assert.That(config.ThemeName).IsEqualTo(DefaultThemeName);
        await Assert.That(config.UseDirectoryUrls).IsTrue();
    }

    /// <summary>Site fields round-trip.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SiteFieldsRoundtrip()
    {
        var config = MkDocsConfigJsonParser.FromJson("{\"site_name\":\"Docs\",\"site_url\":\"https://x.test/\",\"use_directory_urls\":false}"u8);
        await Assert.That(config.SiteName).IsEqualTo("Docs");
        await Assert.That(config.SiteUrl).IsEqualTo("https://x.test/");
        await Assert.That(config.UseDirectoryUrls).IsFalse();
    }

    /// <summary>Theme as a string sets ThemeName directly.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ThemeStringForm()
    {
        var config = MkDocsConfigJsonParser.FromJson("{\"theme\":\"zensical\"}"u8);
        await Assert.That(config.ThemeName).IsEqualTo("zensical");
    }

    /// <summary>Theme as an object reads the <c>name</c> property.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ThemeObjectForm()
    {
        var config = MkDocsConfigJsonParser.FromJson("{\"theme\":{\"name\":\"material3\"}}"u8);
        await Assert.That(config.ThemeName).IsEqualTo("material3");
    }

    /// <summary>Theme as an object without a name falls back to default.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ThemeObjectWithoutName()
    {
        var config = MkDocsConfigJsonParser.FromJson("{\"theme\":{\"palette\":\"dark\"}}"u8);
        await Assert.That(config.ThemeName).IsEqualTo(DefaultThemeName);
    }

    /// <summary>Theme of an unexpected JSON kind also falls back.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ThemeUnexpectedKind()
    {
        var config = MkDocsConfigJsonParser.FromJson("{\"theme\":42}"u8);
        await Assert.That(config.ThemeName).IsEqualTo(DefaultThemeName);
    }

    /// <summary>An unexpected use_directory_urls value falls back to true.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseDirectoryUrlsFallback()
    {
        var config = MkDocsConfigJsonParser.FromJson("{\"use_directory_urls\":\"not-a-bool\"}"u8);
        await Assert.That(config.UseDirectoryUrls).IsTrue();
    }

    /// <summary>Null optional fields and explicit true preserve the documented defaults.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task NullFieldsAndExplicitDirectoryUrls()
    {
        var config = MkDocsConfigJsonParser.FromJson(
            """{"site_name":null,"site_author":"Maintainer","use_directory_urls":true,"theme":{"name":null}}"""u8);

        await Assert.That(config.SiteName).IsEqualTo(string.Empty);
        await Assert.That(config.SiteAuthor).IsEqualTo("Maintainer");
        await Assert.That(config.ThemeName).IsEqualTo(DefaultThemeName);
        await Assert.That(config.UseDirectoryUrls).IsTrue();
    }
}
