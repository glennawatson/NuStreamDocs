// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.IO.Hashing;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Privacy.Tests;

/// <summary>Exercises privacy transforms and option models with shrinkable, offline inputs.</summary>
public class PrivacyFuzzTests
{
    /// <summary>Fixed seed shared by both target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Samples per property.</summary>
    private const int Samples = 256;

    /// <summary>Maximum length of a generated identifier or glob.</summary>
    private const int MaximumLength = 16;

    /// <summary>Longest repeated group needed to check output and deduplication.</summary>
    private const int MaximumCopies = 6;

    /// <summary>Generated case for a responsive image.</summary>
    private const int SrcsetShape = 2;

    /// <summary>Host included by the filter on both plugin modes.</summary>
    private const string AllowedHost = "accept.test";

    /// <summary>Host excluded by the filter on both plugin modes.</summary>
    private const string RejectedHost = "reject.test";

    /// <summary>Alphabet that distinguishes ASCII case, literal punctuation and wildcard bytes.</summary>
    private const string GlobAlphabet = "aAbB-@\u0060[{}]*?";

    /// <summary>Alphabet for candidate strings, excluding wildcard bytes.</summary>
    private const string InputAlphabet = "aAbB-@\u0060[{}]";

    /// <summary>Verifies that four asset forms agree on filtering, retained URLs, and rewritten bytes.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PostRender_GeneratedAssetMarkup_AuditAndRewriteUseSameUrl() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength], Gen.Int[0, 3], Gen.Int[1, MaximumCopies], Gen.Bool, Gen.Bool)
            .Sample(
                static sample => VerifyAssetRendering(sample.Item1, sample.Item2, sample.Item3, sample.Item4, sample.Item5),
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Compares generated anchored glob matches to a table of matching prefixes.</summary>
    [Test]
    public void IsMatch_GeneratedPatterns_AgreesWithReference()
    {
        var patternCharacter = Gen.Int[0, GlobAlphabet.Length - 1].Select(static index => GlobAlphabet[index]);
        var inputCharacter = Gen.Int[0, InputAlphabet.Length - 1].Select(static index => InputAlphabet[index]);
        Gen.Select(Gen.String[patternCharacter, 1, MaximumLength], Gen.String[inputCharacter, 0, MaximumLength])
            .Sample(
                static sample =>
                {
                    var matcher = new UrlPatternMatcher(PrivacyTestHelpers.Utf8(sample.Item1));
                    return matcher.IsMatch(Encoding.UTF8.GetBytes(sample.Item2)) == GlobMatches(sample.Item1, sample.Item2);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);
    }

    /// <summary>Verifies original options remain unchanged when generated hosts and patterns are appended.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Options_GeneratedHostAndPattern_OnlyModifyTheSelectedCopy() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength], Gen.Bool, Gen.Bool)
            .Sample(
                static sample => VerifyOptions(sample.Item1, sample.Item2, sample.Item3),
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies failed URLs survive reporting and the first failure is named.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Constructor_GeneratedFailureList_IncludesOriginalUrls() =>
        Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength].Array[0, MaximumCopies]
            .Sample(
                static paths =>
                {
                    var urls = Array.ConvertAll(paths, static path => $"https://local.test/{path}.png");
                    var failure = new PrivacyDownloadException(urls);
                    return failure.FailedUrls.AsSpan().SequenceEqual(urls)
                        && (urls is []
                            ? failure.Message.Contains("no failed downloads", StringComparison.Ordinal)
                            : failure.Message.Contains(urls[0], StringComparison.Ordinal));
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Checks audit and rewrite against separately constructed output.</summary>
    /// <param name="name">Generated URL path stem.</param>
    /// <param name="shape">HTML asset-reference form.</param>
    /// <param name="copies">Number of repeated references.</param>
    /// <param name="accepted">Whether the host is allowed.</param>
    /// <param name="upperScheme">Whether the scheme uses uppercase bytes.</param>
    /// <returns>True when both modes produce their expected bytes and URL snapshots.</returns>
    private static bool VerifyAssetRendering(string name, int shape, int copies, bool accepted, bool upperScheme)
    {
        var url = $"{(upperScheme ? "HTTPS" : "https")}://{(accepted ? AllowedHost : RejectedHost)}/{name}.png";
        var urlBytes = Encoding.UTF8.GetBytes(url);
        var source = FormatPage(shape, copies, url);
        var options = PrivacyOptions.Default
            .WithAssetDirectory("assets/fuzz/"u8)
            .WithHostsAllowed(AllowedHost);
        PrivacyPlugin rewrite = new(options);
        PrivacyPlugin audit = new(options with { AuditOnly = true });
        var result = Render(rewrite, source);
        var audited = Render(audit, source);
        if (!audited.AsSpan().SequenceEqual(source))
        {
            return false;
        }

        if (!accepted)
        {
            return result.AsSpan().SequenceEqual(source) && rewrite.AuditedUrls is [] && audit.AuditedUrls is [];
        }

        var local = $"/assets/fuzz/{Convert.ToHexStringLower(XxHash3.Hash(urlBytes))}.png";
        return result.AsSpan().SequenceEqual(FormatPage(shape, copies, local))
            && ContainsOnly(rewrite, urlBytes)
            && ContainsOnly(audit, urlBytes);
    }

    /// <summary>Checks the plugin returned exactly the expected URL snapshot.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="expected">Only expected URL.</param>
    /// <returns>True when no other URL was recorded.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ContainsOnly(PrivacyPlugin plugin, byte[] expected) =>
        plugin.AuditedUrls is [var url] && url.AsSpan().SequenceEqual(expected);

    /// <summary>Builds equivalent asset markup for both source URLs and expected local paths.</summary>
    /// <param name="shape">Asset-reference form.</param>
    /// <param name="copies">Number of occurrences.</param>
    /// <param name="url">External URL or local path.</param>
    /// <returns>Page HTML bytes.</returns>
    private static byte[] FormatPage(int shape, int copies, string url)
    {
        var block = shape switch
        {
            0 => $"<img SRC=\"{url}\">",
            1 => $"<link REL=\"icon\" HREF=\"{url}\">",
            SrcsetShape => $"<img SRCSET=\"/local.png 1x, {url} 2x\">",
            _ => $"<style>.x{{background:url(\"{url}\");}}</style>",
        };
        StringBuilder page = new(block.Length * copies);
        _ = page.Insert(0, block, copies);
        return Encoding.UTF8.GetBytes(page.ToString());
    }

    /// <summary>Runs the page gate before the plugin callback, as the build pipeline does.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="source">Page HTML.</param>
    /// <returns>Rendered bytes or the original input if privacy declines.</returns>
    private static byte[] Render(PrivacyPlugin plugin, byte[] source)
    {
        if (!plugin.NeedsRewrite(source))
        {
            return source;
        }

        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext context = new("page.md", default, source, output);
        plugin.PostRender(context);
        return [.. output.WrittenSpan];
    }

    /// <summary>Checks an anchored glob against a table of matching prefixes.</summary>
    /// <param name="pattern">ASCII pattern with star and question-mark wildcards.</param>
    /// <param name="input">Candidate ASCII input.</param>
    /// <returns>True when the pattern matches the entire input.</returns>
    private static bool GlobMatches(string pattern, string input)
    {
        var matches = new bool[pattern.Length + 1][];
        matches[0] = new bool[input.Length + 1];
        matches[0][0] = true;
        for (var p = 1; p <= pattern.Length; p++)
        {
            matches[p] = new bool[input.Length + 1];
            for (var i = 0; i <= input.Length; i++)
            {
                var token = pattern[p - 1];
                matches[p][i] = token is '*'
                    ? matches[p - 1][i] || (i > 0 && matches[p][i - 1])
                    : i > 0 && matches[p - 1][i - 1] && (token is '?' || char.ToUpperInvariant(token) == char.ToUpperInvariant(input[i - 1]));
            }
        }

        return matches[pattern.Length][input.Length];
    }

    /// <summary>Checks that a generated option copy keeps unrelated fields intact.</summary>
    /// <param name="stem">Generated path and host stem.</param>
    /// <param name="auditOnly">Whether to switch to audit mode.</param>
    /// <param name="generateCsp">Whether to request CSP hashes.</param>
    /// <returns>True when the new options and their source remain independent.</returns>
    private static bool VerifyOptions(string stem, bool auditOnly, bool generateCsp)
    {
        var original = PrivacyOptions.Default.ClearHostsAllowed().ClearUrlExcludePatterns();
        var host = $"{stem}.test";
        var pattern = $"https://{host}/*.png";
        var generated = original
            .AddHostsAllowed(host)
            .AddUrlExcludePatterns(pattern) with { AuditOnly = auditOnly, GenerateCspManifest = generateCsp };

        return original.HostsAllowed is [] && original.UrlExcludePatterns is []
            && generated.HostsAllowed is [var oneHost] && Encoding.UTF8.GetString(oneHost) == host
            && generated.UrlExcludePatterns is [var onePattern] && Encoding.UTF8.GetString(onePattern) == pattern
            && generated.AuditOnly == auditOnly && generated.GenerateCspManifest == generateCsp
            && generated.DownloadTimeout == original.DownloadTimeout;
    }
}
