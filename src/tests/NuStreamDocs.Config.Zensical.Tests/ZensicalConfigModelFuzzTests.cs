// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Config.MkDocs;

namespace NuStreamDocs.Config.Zensical.Tests;

/// <summary>Checks generated UTF-8 TOML options against their reader, builder, and JSON representations.</summary>
public class ZensicalConfigModelFuzzTests
{
    /// <summary>Fixed starting seed.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Examples per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum length of a generated identifier.</summary>
    private const int MaximumWordLength = 16;

    /// <summary>TOML literal for a true Boolean value.</summary>
    private const string TrueLiteral = "true";

    /// <summary>TOML literal for a false Boolean value.</summary>
    private const string FalseLiteral = "false";

    /// <summary>Gets safe ASCII identifiers for option keys and values.</summary>
    private static Gen<string> Words => Gen.String[Gen.Char.AlphaNumeric, 1, MaximumWordLength];

    /// <summary>Generated site metadata is loaded from both reader shapes and applied to the builder.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>The property test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ReadsAndAppliesGeneratedMetadata(CancellationToken cancellationToken) =>
        Gen.Select(Words, Words, Gen.Bool, Gen.Bool, Gen.Bool).SampleAsync(
            async (name, theme, directoryUrls, nestTheme, useCrLf) =>
            {
                var siteName = $"Café # {name}";
                var url = $"https://docs.example.test/{name}/";
                var author = $"Équipe {name}";
                var tomlTheme = nestTheme ? $"[theme]\nname = \"{theme}\"" : $"theme = '{theme}'";
                var toml = $"site_name = '{siteName}'\nsite_url = \"{url}\"\nsite_author = '{author}'\nuse_directory_urls = {(directoryUrls ? TrueLiteral : FalseLiteral)}\n{tomlTheme}";
                var bytes = Encoding.UTF8.GetBytes(useCrLf ? toml.Replace("\n", "\r\n", StringComparison.Ordinal) : toml);
                var expected = new MkDocsConfig(siteName, url, theme, directoryUrls, author);
                ZensicalConfigReader reader = new();
                await using MemoryStream stream = new(bytes);

                await Assert.That(reader.Read(bytes)).IsEqualTo(expected);
                await Assert.That(await reader.ReadAsync(stream, cancellationToken)).IsEqualTo(expected);
                var builder = new DocBuilder().UseZensicalConfig(bytes);
                await Assert.That(Encoding.UTF8.GetString(builder.SiteName())).IsEqualTo(siteName);
                await Assert.That(Encoding.UTF8.GetString(builder.SiteUrl())).IsEqualTo(url);
                await Assert.That(Encoding.UTF8.GetString(builder.SiteAuthor())).IsEqualTo(author);
                await Assert.That(builder.UseDirectoryUrlsEnabled).IsEqualTo(directoryUrls);
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Dotted tables preserve typed values without swallowing a following independent table.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void NestedOptionsKeepValueKindsAndTableBoundaries() =>
        Gen.Select(Words, Gen.Int, Gen.Bool).Sample(
            VerifyNestedOptions,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Adjacent parent and child tables share one object regardless of their declaration order.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>The property test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ThemeMetadataSurvivesDottedChildren(CancellationToken cancellationToken) =>
        Gen.Select(Words, Gen.Bool, Gen.Bool).SampleAsync(
            async (suffix, childrenFirst, swapChildren) =>
            {
                var theme = $"dark-{suffix}";
                var toml = FormatTheme(theme, suffix.Length, childrenFirst, swapChildren);
                var source = Encoding.UTF8.GetBytes(toml);
                ZensicalConfigReader reader = new();
                await using MemoryStream stream = new(source);
                await Assert.That(reader.Read(source).ThemeName).IsEqualTo(theme);
                await Assert.That((await reader.ReadAsync(stream, cancellationToken)).ThemeName).IsEqualTo(theme);
                await Assert.That(ReadThemeOptions(source)).IsEqualTo((theme, true, suffix.Length));
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>A valid TOML boolean cannot be used as the required string-valued site name.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>The property test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RejectsNonTextSiteName(CancellationToken cancellationToken) =>
        Gen.Select(Words, Gen.Bool).SampleAsync(
            async (author, name) =>
            {
                var source = Encoding.UTF8.GetBytes($"site_author = '{author}'\nsite_name = {(name ? TrueLiteral : FalseLiteral)}");
                ZensicalConfigReader reader = new();
                await using MemoryStream stream = new(source);
                await Assert.That(() => reader.Read(source)).Throws<InvalidOperationException>();
                await Assert.That(async () => { _ = await reader.ReadAsync(stream, cancellationToken); }).Throws<InvalidOperationException>();
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Hashes inside quoted TOML values survive, while trailing comments do not become metadata.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>The property test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task QuotedValueSeparatesContentFromComment(CancellationToken cancellationToken) =>
        Gen.Select(Words, Gen.Bool).SampleAsync(
            async (name, literal) =>
            {
                var value = $"Café # {name}";
                var quote = literal ? '\'' : '"';
                var source = Encoding.UTF8.GetBytes($"site_name = {quote}{value}{quote} # comment {quote}");
                ZensicalConfigReader reader = new();
                await using MemoryStream stream = new(source);
                await Assert.That(reader.Read(source).SiteName).IsEqualTo(value);
                await Assert.That((await reader.ReadAsync(stream, cancellationToken)).SiteName).IsEqualTo(value);
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Only a hash after a complete TOML string begins a comment.</summary>
    /// <param name="raw">The TOML value and its trailing text.</param>
    /// <param name="expected">Expected site name.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("\"Guide\\\"s # text\" # comment", """Guide\"s # text""")]
    [Arguments("""'Guide\'#adjacent""", """Guide\""")]
    [Arguments("'unfinished # text", "'unfinished # text")]
    [Arguments("'Guide # text' suffix # comment", "'Guide # text' suffix # comment")]
    public async Task QuotedCommentBoundaries(string raw, string expected)
    {
        ZensicalConfigReader reader = new();
        await Assert.That(reader.Read(Encoding.UTF8.GetBytes($"site_name = {raw}")).SiteName).IsEqualTo(expected);
    }

    /// <summary>Creates parent and sibling tables in independently selected orders.</summary>
    /// <param name="theme">Theme name stored on the parent table.</param>
    /// <param name="paletteSize">Number stored in the palette table.</param>
    /// <param name="childrenFirst">Whether the parent table comes last.</param>
    /// <param name="swapChildren">Whether to emit the second child first.</param>
    /// <returns>TOML content containing one table family.</returns>
    private static string FormatTheme(string theme, int paletteSize, bool childrenFirst, bool swapChildren)
    {
        var parent = $"[theme]\nname = '{theme}'\n";
        const string features = "[theme.features]\nsearch = true\n";
        var palette = string.Create(CultureInfo.InvariantCulture, $"[ theme . palette ]\ncolors = {paletteSize}\n");
        var children = swapChildren ? palette + features : features + palette;
        return childrenFirst ? children + parent : parent + children;
    }

    /// <summary>Reads the converted parent and sibling values from the same JSON object.</summary>
    /// <param name="source">UTF-8 TOML bytes.</param>
    /// <returns>Theme name, search setting, and palette size.</returns>
    private static (string? Theme, bool Search, int Colors) ReadThemeOptions(byte[] source)
    {
        ArrayBufferWriter<byte> sink = new();
        using (Utf8JsonWriter writer = new(sink))
        {
            TomlToJson.Convert(source, writer);
        }

        using var document = JsonDocument.Parse(sink.WrittenMemory);
        var themeObject = document.RootElement.GetProperty("theme");
        return (themeObject.GetProperty("name").GetString(),
            themeObject.GetProperty("features").GetProperty("search").GetBoolean(),
            themeObject.GetProperty("palette").GetProperty("colors").GetInt32());
    }

    /// <summary>Compares converted values with a generated pair of independent table models.</summary>
    /// <param name="caption">Text value used in the second table.</param>
    /// <param name="entryCount">Numeric value in the nested options.</param>
    /// <param name="flag">Boolean value in the nested options.</param>
    /// <returns>True when all options retain their values and JSON types.</returns>
    private static bool VerifyNestedOptions(string caption, int entryCount, bool flag)
    {
        var source = string.Create(CultureInfo.InvariantCulture, $"[extra.build]\ncounter = {entryCount}\nenabled = {(flag ? TrueLiteral : FalseLiteral)}\n[preview]\nname = '{caption}'");
        ArrayBufferWriter<byte> sink = new();
        using (Utf8JsonWriter writer = new(sink))
        {
            TomlToJson.Convert(Encoding.UTF8.GetBytes(source), writer);
        }

        using var document = JsonDocument.Parse(sink.WrittenMemory);
        var root = document.RootElement;
        var build = root.GetProperty("extra").GetProperty("build");
        return build.GetProperty("counter").GetInt32() == entryCount
            && build.GetProperty("enabled").GetBoolean() == flag
            && root.GetProperty("preview").GetProperty("name").GetString() == caption;
    }
}
