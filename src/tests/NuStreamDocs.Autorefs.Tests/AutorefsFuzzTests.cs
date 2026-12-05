// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;

namespace NuStreamDocs.Autorefs.Tests;

/// <summary>Checks generated cross-reference IDs, fragments, and Markdown rewrites.</summary>
public class AutorefsFuzzTests
{
    /// <summary>Maximum generated ID component length.</summary>
    private const int NameLength = 20;

    /// <summary>Number of generated inputs per property.</summary>
    private const int Samples = 128;

    /// <summary>Fixed seed for matching cases across target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Registry replacement and both resolve APIs agree on whether a fragment is used.</summary>
    /// <param name="presized">Whether to use an explicit capacity rather than the compact table.</param>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RegistryOverwritePreservesEncodedTarget(bool presized) =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.OneOf(string.Empty, "id", "elsewhere"))
            .Sample(
                sample =>
                {
                    var (name, fragmentKind) = sample;
                    var id = $"entry-{name}";
                    var fragment = fragmentKind == "id" ? id : fragmentKind;
                    var page = $"/guide/{name}/";
                    var registry = presized ? new AutorefsRegistry(1) : new();
                    var key = Encoding.UTF8.GetBytes(id);
                    registry.Register(key, "/before/"u8.ToArray(), "old"u8);
                    registry.Register(key, Encoding.UTF8.GetBytes(page), Encoding.UTF8.GetBytes(fragment));
                    key[0] = 0;
                    var originalKey = Encoding.UTF8.GetBytes(id);
                    var expected = fragment.Length == 0 ? page : $"{page}#{fragment}";
                    var sink = new ArrayBufferWriter<byte>();
                    return registry.Count == 1
                        && registry.TryResolve(originalKey, out var ownedUrl)
                        && registry.TryResolveInto(originalKey, sink)
                        && Encoding.UTF8.GetString(ownedUrl) == expected
                        && Encoding.UTF8.GetString(sink.WrittenSpan) == expected
                        && !registry.TryResolveInto(key, sink)
                        && Encoding.UTF8.GetString(sink.WrittenSpan) == expected;
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Only the generated ordinary reference rewrites; definitions, code and counts remain intact.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkdownLinksResolveWithoutChangingDefinitionsOrCode() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.OneOf("T", "M", "P"))
            .Sample(
                static sample =>
                {
                    var (name, kind) = sample;
                    var target = $"{kind}:Guide.{name}";
                    var code = $"`[example][{target}]`";
                    var definition = $"[local-{name}]: /guide/{name}/";
                    var reference = $"[Manual][local-{name}]";
                    var source = Encoding.UTF8.GetBytes($"{code} [API][{target}] {reference}\n\n{definition}\n");
                    var staged = new ArrayBufferWriter<byte>();
                    AutorefsReferenceLinkPreprocessor.Rewrite(source, staged);
                    var html = new ArrayBufferWriter<byte>();
                    MarkdownRenderer.Render(staged.WrittenSpan, html);
                    var registry = new AutorefsRegistry(1);
                    registry.Register(Encoding.UTF8.GetBytes(target), "/api/"u8.ToArray(), "item"u8);
                    var output = new ArrayBufferWriter<byte>();
                    var (resolved, missing) = AutorefsRewriter.RewriteSpan(html.WrittenSpan, registry, output, NullLogger.Instance, "source.md");
                    return resolved == 1 && missing == 0
                        && Encoding.UTF8.GetString(output.WrittenSpan).Contains(
                            $"<code>[example][{target}]</code> <a href=\"/api/#item\">API</a> <a href=\"/guide/{name}/\">Manual</a>",
                            StringComparison.Ordinal);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Both generated heading and manual-anchor IDs remain visible after quoted greater-than signs.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void QuotedAngleDoesNotHideManualAnchorId() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    const int ExpectedCount = 2;
                    var (name, singleQuote) = sample;
                    var quote = singleQuote ? '\'' : '"';
                    var heading = $"heading-{name}";
                    var anchor = $"anchor-{name}";
                    var metadata = $"title={quote}before > {name} after{quote}";
                    var html = $"<h2 {metadata} id=\"{heading}\">{name}</h2><a {metadata} id=\"{anchor}\"></a>";
                    var registry = new AutorefsRegistry(ExpectedCount);
                    HeadingIdScanner.ScanAndRegister(Encoding.UTF8.GetBytes(html), "/guide/"u8.ToArray(), registry);
                    return registry.Count == ExpectedCount
                        && registry.TryResolve(Encoding.UTF8.GetBytes(heading), out var headingUrl)
                        && registry.TryResolve(Encoding.UTF8.GetBytes(anchor), out var anchorUrl)
                        && Encoding.UTF8.GetString(headingUrl) == $"/guide/#{heading}"
                        && Encoding.UTF8.GetString(anchorUrl) == $"/guide/#{anchor}";
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Only IDs on real heading and anchor elements are visible across generated markup contexts.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkupExamplesNeverRegisterAsTargets() =>
        Gen.Select(
                Gen.String[Gen.Char.AlphaNumeric, 1, NameLength],
                Gen.OneOf(
                    "<!--EXAMPLE-->",
                    "<script>EXAMPLE</script>",
                    "<STYLE>EXAMPLE</STYLE>",
                    "<title>EXAMPLE</title>",
                    "<TEXTAREA>EXAMPLE</TEXTAREA>",
                    "<p title='EXAMPLE'>text</p>",
                    "<?example?><p title='EXAMPLE'>text</p>",
                    "<span>id=plain</span>",
                    "a reader's <strong>id=word</strong>",
                    "id=before<TABLE>details</TABLE>"),
                Gen.Bool)
            .Sample(
                static (id, wrapper, anchor) =>
                {
                    var hidden = $"<h2 id=hidden-{id}>sample</h2><a id=other-{id}></a>";
                    var example = wrapper.Replace("EXAMPLE", hidden, StringComparison.Ordinal);
                    var name = anchor ? "A" : "H3";
                    var target = $"<{name} title='literal id=decoy' id={id}>word</{name}>";
                    var page = Encoding.UTF8.GetBytes($"{example}{target}{example} unfinished id=");
                    var registry = new AutorefsRegistry();
                    HeadingIdScanner.ScanAndRegister(page, "/guide/"u8.ToArray(), registry);
                    return registry.Count == 1 && registry.TryResolve(Encoding.UTF8.GetBytes(id), out var url)
                        && Encoding.UTF8.GetString(url) == $"/guide/#{id}";
                },
                seed: Seed,
                iter: Samples,
                threads: 1);
}
