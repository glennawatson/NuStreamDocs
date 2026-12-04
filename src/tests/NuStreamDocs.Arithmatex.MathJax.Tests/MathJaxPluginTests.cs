// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using CsCheck;
using NuStreamDocs.Building;

namespace NuStreamDocs.Arithmatex.MathJax.Tests;

/// <summary>Coverage tests for <see cref="MathJaxPlugin"/>.</summary>
public class MathJaxPluginTests
{
    /// <summary>JavaScript regex options round-trip as literal values and the loader URL stays in its attribute.</summary>
    /// <param name="cancellationToken">Cancellation for generated options.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task WriteHeadExtra_GeneratedOptions_KeepsScriptAndAttributeBoundaries(CancellationToken cancellationToken)
    {
        const int Samples = 96;
        const int MaxWordLength = 18;
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxWordLength];
        var parts = Gen.OneOf<(string Text, string Escaped)>(
            ("-", "-"),
            ("'", @"\'"),
            (@"\d", @"\\d"),
            ("<", @"\u003c"),
            ("\r", @"\r"),
            ("\n", @"\n"),
            ("\u2028", @"\u2028"),
            ("\u2029", @"\u2029"),
            ("\t", "\t"),
            ("数", "数"));
        await Gen.Select(labels, parts, parts).SampleAsync(
            async (label, process, ignore) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var options = MathJaxOptions.Default
                    .WithLoaderUrl($"https://runtime.example.test/math.js?channel={label}&load=\"math\"")
                    .WithProcessHtmlClass($"{label}{process.Text}β")
                    .WithIgnoreHtmlClass($"{label}{ignore.Text}ğ");
                var plugin = new MathJaxPlugin(options);
                var writer = new ArrayBufferWriter<byte>();
                plugin.WriteHeadExtra(writer);
                var rendered = Encoding.UTF8.GetString(writer.WrittenSpan);
                await Assert.That(rendered).Contains($"options:{{ignoreHtmlClass:'{label}{ignore.Escaped}ğ',processHtmlClass:'{label}{process.Escaped}β'}}");
                await Assert.That(rendered).EndsWith($"</script><script src=\"https://runtime.example.test/math.js?channel={label}&amp;load=&quot;math&quot;\" async></script>");
            },
            iter: Samples);
    }

    /// <summary>Default head fragment includes the inline config + the CDN loader script.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultHeadIncludesConfigAndLoader()
    {
        MathJaxPlugin plugin = new();
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        var rendered = Encoding.UTF8.GetString(sink.WrittenSpan);

        await Assert.That(rendered).Contains("window.MathJax");
        await Assert.That(rendered).Contains("processHtmlClass:'arithmatex'");
        await Assert.That(rendered).Contains("nstd:page-load");
        await Assert.That(rendered).Contains("typesetPromise");
        await Assert.That(rendered).Contains($"<script src=\"{(string)MathJaxOptions.Default.LoaderUrl}\" async></script>");
    }

    /// <summary>Unspecified option fields use the same config and loader as explicit defaults.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnspecifiedFields_EmitTheDefaultHead()
    {
        var plugin = new MathJaxPlugin(default);
        var actual = new ArrayBufferWriter<byte>();
        var expected = new ArrayBufferWriter<byte>();

        plugin.WriteHeadExtra(actual);
        new MathJaxPlugin().WriteHeadExtra(expected);

        await Assert.That(plugin.Name.SequenceEqual("mathjax"u8)).IsTrue();
        await Assert.That(actual.WrittenSpan.SequenceEqual(expected.WrittenSpan)).IsTrue();
    }

    /// <summary>Tweaked options flow through to the rendered head.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CustomOptionsFlowThrough()
    {
        var opts = MathJaxOptions.Default
            .WithLoaderUrl("https://example.com/mathjax.js")
            .WithProcessHtmlClass("math")
            .WithIgnoreHtmlClass("no-math");

        MathJaxPlugin plugin = new(opts);
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        var rendered = Encoding.UTF8.GetString(sink.WrittenSpan);

        await Assert.That(rendered).Contains("https://example.com/mathjax.js");
        await Assert.That(rendered).Contains("processHtmlClass:'math'");
        await Assert.That(rendered).Contains("ignoreHtmlClass:'no-math'");
    }

    /// <summary>Single quotes inside a class regex get escaped so the inline JS stays parseable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SingleQuotesInClassesAreEscaped()
    {
        var opts = MathJaxOptions.Default.WithProcessHtmlClass("foo'bar");
        MathJaxPlugin plugin = new(opts);
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        var rendered = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(rendered).Contains(@"processHtmlClass:'foo\'bar'");
    }

    /// <summary><c>UseMathJax()</c> overloads register the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuilderExtensionsRegister()
    {
        var defaults = new DocBuilder().UseMathJax();
        await Assert.That(defaults).IsNotNull();

        var configured = new DocBuilder().UseMathJax(static o => o.WithProcessHtmlClass("math"));
        await Assert.That(configured).IsNotNull();

        var optionsOverload = new DocBuilder().UseMathJax(MathJaxOptions.Default);
        await Assert.That(optionsOverload).IsNotNull();
    }
}
