// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.ExternalLinks.Tests;

/// <summary>Checks host classification and external-anchor output with shrinkable inputs.</summary>
public class ExternalLinksFuzzTests
{
    /// <summary>Number of generated inputs per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum length of generated text fields.</summary>
    private const int TextLength = 20;

    /// <summary>Fixed seed for matching cases across target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Common opening markup for an anchor with an href.</summary>
    private const string AnchorPrefix = "<a href=";

    /// <summary>New-tab attribute appended by the rewrite.</summary>
    private const string Target = " target=\"_blank\"";

    /// <summary>URLs retain their host spelling; only exact host matches are internal, ignoring ASCII case.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void UrlAuthorityClassification() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, TextLength], Gen.OneOf("htTP://", "HTTPS://", "//"), Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, scheme, ipv6) = sample;
                    var host = ipv6 ? "[2001:DB8::9]" : $"{label}.example";
                    var hostBytes = Encoding.UTF8.GetBytes(host);
                    var mismatch = Encoding.UTF8.GetBytes($"{(char.ToLowerInvariant(host[0]) is 'r' ? 's' : 'r')}{host[1..]}");
                    var suffixHost = Encoding.UTF8.GetBytes($"{host}.another");
                    var url = Encoding.UTF8.GetBytes($"{scheme}user@{host}:443/{label}?who=elsewhere#here");
                    return ExternalLinkHost.TryGetHost(url, out var actual)
                        && actual.SequenceEqual(hostBytes)
                        && ExternalLinkHost.IsInternal(actual, Encoding.UTF8.GetBytes(host.ToLowerInvariant()), [])
                        && ExternalLinkHost.IsInternal(actual, suffixHost, [mismatch, suffixHost, hostBytes])
                        && !ExternalLinkHost.IsInternal(actual, suffixHost, [mismatch, suffixHost])
                        && !ExternalLinkHost.TryGetHost(url.AsSpan(scheme.Length - 1), out _);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Configured link attributes, escaping and class skips survive a complete rewrite and a second pass.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OptionControlledAnchorOutput() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, TextLength], Gen.Bool, Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (text, addTarget, addIcon, addRel) = sample;
                    var options = ExternalLinksOptions.Default with
                    {
                        AddTarget = addTarget,
                        AddIcon = addIcon,
                        Rel = addRel ? "nofollow"u8.ToArray() : [],
                        HiddenLabel = Encoding.UTF8.GetBytes($"{text} & <next>"),
                        SkipClasses = [Encoding.UTF8.GetBytes(text)],
                    };
                    var open = $"{AnchorPrefix}\"https://{text}.example/\"";
                    var skip = $"{open} class=\"leading {text}\">skip</a>";
                    var protectedCode = $"<code>{open}>protected</a></code>";
                    var input = $"{protectedCode}{open}>{text}</a>{skip}";
                    var marker = addIcon ? "nd-external nd-external--icon" : "nd-external";
                    var label = addTarget ? $"<span class=\"nd-external__label\"> {text} &amp; &lt;next&gt;</span>" : string.Empty;
                    var rel = addRel ? " rel=\"nofollow\"" : string.Empty;
                    var expected = $"{protectedCode}{open} class=\"{marker}\"{rel}{(addTarget ? Target : string.Empty)}>{text}{label}</a>{skip}";
                    return Rewrite(input, options) == expected && Rewrite(expected, options) == expected;
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>A quoted greater-than sign never terminates an anchor opener or swallows inserted attributes.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void QuotedGreaterThanPreservesAnchorBoundaries() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, TextLength], Gen.Bool, Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (text, singleQuote, titleFirst, mixedQuotes) = sample;
                    var quote = singleQuote ? '\'' : '"';
                    var embeddedQuote = (mixedQuotes, singleQuote) switch
                    {
                        (true, true) => "\"",
                        (true, false) => "'",
                        _ => string.Empty,
                    };
                    var title = $"title={quote}{text}{embeddedQuote}>{text}{quote}";
                    var href = $"href={quote}https://{text}.example/{quote}";
                    var attributes = titleFirst ? $"{title} {href}" : $"{href} {title}";
                    var expected = $"<a {attributes} class=\"nd-external\"{Target}>{text}</a>";
                    var options = ExternalLinksOptions.Default with { HiddenLabel = [], Rel = [] };
                    return Rewrite($"<a {attributes}>{text}</a>", options) == expected;
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Runs the normal HTML rewrite when the plugin recognizes a candidate page.</summary>
    /// <param name="html">The input HTML.</param>
    /// <param name="options">The external link options.</param>
    /// <returns>The rewritten or unchanged HTML.</returns>
    private static string Rewrite(string html, ExternalLinksOptions options)
    {
        var source = Encoding.UTF8.GetBytes(html);
        var plugin = new ExternalLinksPlugin(options);
        if (!plugin.NeedsRewrite(source))
        {
            return html;
        }

        var sink = new ArrayBufferWriter<byte>();
        var context = new PagePostRenderContext("link.md", default, source, sink);
        plugin.PostRender(in context);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
