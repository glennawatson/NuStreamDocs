// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Comments.Tests;

/// <summary>Models the giscus settings exposed by the rendered comments section.</summary>
public sealed class CommentsModelFuzzTests
{
    /// <summary>Fixed seed for the generated options and frontmatter cases.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Number of generated pages.</summary>
    private const int Samples = 128;

    /// <summary>Maximum generated identifier length.</summary>
    private const int MaximumWordLength = 16;

    /// <summary>Unmodified article preceding the widget.</summary>
    private const string Article = "<article>Content</article>";

    /// <summary>Recognized booleans and values that fall back to the site setting.</summary>
    private static readonly string?[] PageSettings = [null, "true", "false", "True", "False", "unknown"];

    /// <summary>Page override and site default decide whether correctly encoded settings are emitted.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PostRenderCombinesSiteAndPageOptions() =>
        Gen.Select(
            Gen.String[Gen.Char.AlphaNumeric, 1, MaximumWordLength],
            Gen.Int[0, PageSettings.Length - 1].Select(static index => PageSettings[index]),
            Gen.Bool,
            Gen.Bool,
            Gen.Bool).Sample(VerifyPage, seed: Seed, iter: Samples, threads: 1);

    /// <summary>Checks the widget settings using XML attribute decoding rather than the product escaper.</summary>
    /// <param name="word">Identifier shared by distinct option values.</param>
    /// <param name="pageSetting">Frontmatter value, when the page declares one.</param>
    /// <param name="siteDefault">Default when no boolean is declared.</param>
    /// <param name="strict">Whether giscus matches the title exactly.</param>
    /// <param name="reactions">Whether post reactions are available.</param>
    /// <returns>True when output matches the independent settings model.</returns>
    private static bool VerifyPage(string word, string? pageSetting, bool siteDefault, bool strict, bool reactions)
    {
        var category = $"Café {word} & <\"docs\">";
        var darkTheme = $"/theme/{word}.css?a=1&b=2";
        var options = CommentsOptions.Create(Encoding.UTF8.GetBytes($"owner/{word}"), "repo-id"u8, Encoding.UTF8.GetBytes(category), "cat-id"u8) with
        {
            EnabledByDefault = siteDefault,
            Strict = strict,
            ReactionsEnabled = reactions,
            Mapping = [.. "og:title"u8],
            InputPosition = [.. "top"u8],
            Loading = [.. "eager"u8],
            Language = [.. "fr"u8],
            Theme = [.. "light_high_contrast"u8],
            DarkTheme = Encoding.UTF8.GetBytes(darkTheme),
        };

        var source = pageSetting is null ? "# Page" : $"---\r\ncomments: {pageSetting}\r\n---\r\n# Page";
        var result = Render(options, source);
        var enabled = pageSetting switch
        {
            "true" or "True" => true,
            "false" or "False" => false,
            _ => siteDefault,
        };
        if (!enabled)
        {
            return result == Article;
        }

        const string marker = " data-nd-comments";
        const string xmlMarker = $"{marker}=\"\"";
        var section = XElement.Parse(result[Article.Length..].Replace(marker, xmlMarker, StringComparison.Ordinal));
        (string Name, string Value)[] expected =
        [
            ("data-repo", $"owner/{word}"),
            ("data-repo-id", "repo-id"),
            ("data-category", category),
            ("data-category-id", "cat-id"),
            ("data-mapping", "og:title"),
            ("data-strict", strict ? "1" : "0"),
            ("data-reactions-enabled", reactions ? "1" : "0"),
            ("data-input-position", "top"),
            ("data-loading", "eager"),
            ("data-lang", "fr"),
            ("data-nd-theme", "light_high_contrast"),
            ("data-nd-dark-theme", darkTheme),
        ];
        return result.StartsWith(Article, StringComparison.Ordinal)
            && section.Name.LocalName == "section"
            && MatchesSettings(section, expected);
    }

    /// <summary>Checks the decoded attributes against their original option values.</summary>
    /// <param name="section">Parsed widget markup.</param>
    /// <param name="expected">Expected attribute names and values.</param>
    /// <returns>True when all options round-trip.</returns>
    private static bool MatchesSettings(XElement section, (string Name, string Value)[] expected)
    {
        for (var index = 0; index < expected.Length; index++)
        {
            var (name, value) = expected[index];
            if ((string?)section.Attribute(name) != value)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Rewrites a page through the plugin entry point.</summary>
    /// <param name="options">Configured widget settings.</param>
    /// <param name="source">Page Markdown.</param>
    /// <returns>Rendered HTML.</returns>
    private static string Render(CommentsOptions options, string source)
    {
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext page = new("guide.md", Encoding.UTF8.GetBytes(source), "<article>Content</article>"u8, output);
        new CommentsPlugin(options).PostRender(in page);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
