// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Csp.Tests;

/// <summary>Checks generated policy options, hash tokens, and the placement of HTML meta policies.</summary>
public class CspFuzzTests
{
    /// <summary>Number of cases generated for each property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum length of the generated content tokens.</summary>
    private const int IdentifierLength = 20;

    /// <summary>Fixed seed for matching cases across target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Policy hashes cover the actual UTF-8 bodies and are independent for scripts and styles.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void HashAndTransportOptionsGiveExpectedPolicy() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, IdentifierLength], Gen.Bool, Gen.Bool, Gen.Bool, Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, hashScripts, hashStyles, upgrade, enabled, reportOnly) = sample;
                    var script = $"/* café {label} */\r\n";
                    var style = $"\n/* style {label} */\n";
                    var options = CreateOptions(label) with
                    {
                        HashInlineScripts = hashScripts,
                        HashInlineStyles = hashStyles,
                        UpgradeInsecureRequests = upgrade,
                        Enabled = enabled,
                        Mode = reportOnly ? CspMode.ReportOnly : CspMode.Enforce,
                    };
                    var html = $"<head><script>{script}</script><style>{style}</style></head><p>{label}</p>";
                    var output = Render(html, options);
                    var header = Encoding.UTF8.GetString(CspBuilder.Build([], [], options));
                    var compatible = header.Contains($"default-src https://{label}.example", StringComparison.Ordinal)
                        && header.Contains("frame-ancestors 'none'", StringComparison.Ordinal)
                        && header.Contains("report-to policy", StringComparison.Ordinal)
                        && header.Contains($"report-uri /diagnostics/{label}", StringComparison.Ordinal);
                    var mode = reportOnly ? "Content-Security-Policy-Report-Only" : "Content-Security-Policy";
                    return compatible && (!enabled
                        ? output == html
                        : output.Contains($"http-equiv=\"{mode}\"", StringComparison.Ordinal)
                            && CheckMetaPolicy(output, options, script, style, label));
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>The meta policy does not split a quoted head or charset attribute at a greater-than sign.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MetaPolicyIsAfterQuotedOpeners() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, IdentifierLength], Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, singleQuote, charset) = sample;
                    var quote = singleQuote ? '\'' : '"';
                    var opener = $"<head data-label={quote}{label}>{label}{quote}>";
                    var charsetTag = charset ? $"\n<meta charset=\"utf-8\" data-label={quote}{label}>{label}{quote}>" : string.Empty;
                    var remainder = $"\n<title>{label}</title></head>";
                    var prefix = opener + charsetTag;
                    var output = Render(prefix + remainder, CspOptions.Default);
                    return output.StartsWith($"{prefix}<meta http-equiv=\"Content-Security-Policy\"", StringComparison.Ordinal)
                        && output.EndsWith(remainder, StringComparison.Ordinal);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>The emitted attribute has the same directive bytes as an owned public meta policy, with HTML escaping.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MetaAttributeMatchesOwnedPolicy() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, IdentifierLength], Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, hashStyles, upgrade) = sample;
                    var literal = Encoding.UTF8.GetBytes($"/{label}?lang=café&detail=\"<{label}>\"");
                    var options = CreateOptions(label)
                        .AllowSource("img-src"u8, literal)
                        .AllowSource("connect-src"u8, literal)
                        .AllowSource("manifest-src"u8, literal)
                        .WithExtraDirective(Encoding.UTF8.GetBytes($"x-local-{label} &quot; \"quoted\"")) with
                    {
                        HashInlineStyles = hashStyles,
                        UpgradeInsecureRequests = upgrade,
                    };
                    var first = CspBuilder.BuildForMetaElement([], [], options);
                    var other = CspBuilder.BuildForMetaElement([], [], options);
                    var expected = Encoding.UTF8.GetString(other)
                        .Replace("&", "&amp;", StringComparison.Ordinal)
                        .Replace("\"", "&quot;", StringComparison.Ordinal);
                    first[0] = 0;
                    return other[0] != 0
                        && Render("<head></head>", options) == $"<head><meta http-equiv=\"Content-Security-Policy\" content=\"{expected}\">\n</head>";
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Checks the enabled meta policy against independent digests and its available directives.</summary>
    /// <param name="output">The emitted HTML.</param>
    /// <param name="options">The page's policy options.</param>
    /// <param name="script">The inline script body.</param>
    /// <param name="style">The inline style body.</param>
    /// <param name="label">The generated host label.</param>
    /// <returns>True when enabled directives match the page's content and transport.</returns>
    private static bool CheckMetaPolicy(string output, in CspOptions options, string script, string style, string label)
    {
        var scriptSource = options.HashInlineScripts ? HashSource(script) : "'unsafe-inline'";
        var styleSource = options.HashInlineStyles ? HashSource(style) : "'unsafe-inline'";
        return output.Contains($"script-src 'self' {scriptSource}", StringComparison.Ordinal)
            && output.Contains($"style-src 'self' {styleSource}", StringComparison.Ordinal)
            && output.Contains($"connect-src https://api-{label}.example", StringComparison.Ordinal)
            && output.Contains("upgrade-insecure-requests", StringComparison.Ordinal) == options.UpgradeInsecureRequests
            && !output.Contains("frame-ancestors", StringComparison.Ordinal)
            && !output.Contains("report-uri", StringComparison.Ordinal)
            && !output.Contains("report-to", StringComparison.Ordinal);
    }

    /// <summary>Builds one model with a mix of header-only and meta-compatible directives.</summary>
    /// <param name="label">The generated host label.</param>
    /// <returns>The options for the generated case.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static CspOptions CreateOptions(string label) =>
        CspOptions.Default.WithDefaultSrc(Encoding.UTF8.GetBytes($"https://{label}.example"))
            .AllowSource("connect-src"u8, Encoding.UTF8.GetBytes($"https://api-{label}.example"))
            .WithFrameAncestors("'none'"u8)
            .WithExtraDirective("report-to policy"u8)
            .WithReportUri(Encoding.UTF8.GetBytes($"/diagnostics/{label}"));

    /// <summary>Calculates an expected CSP token from the complete UTF-8 body.</summary>
    /// <param name="body">The inline script or style body.</param>
    /// <returns>The quoted SHA-256 source token.</returns>
    private static string HashSource(string body) => $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(body)))}'";

    /// <summary>Runs the normal plugin prefilter and post-render hook.</summary>
    /// <param name="html">The input HTML.</param>
    /// <param name="options">The policy options.</param>
    /// <returns>The rewritten page or its original bytes.</returns>
    private static string Render(string html, in CspOptions options)
    {
        var plugin = new CspPlugin(options);
        var source = Encoding.UTF8.GetBytes(html);
        if (!plugin.NeedsRewrite(source))
        {
            return html;
        }

        var output = new ArrayBufferWriter<byte>();
        var context = new PagePostRenderContext("policy.md", default, source, output);
        plugin.PostRender(in context);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
