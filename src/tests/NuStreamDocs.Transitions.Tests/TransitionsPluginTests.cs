// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using CsCheck;

namespace NuStreamDocs.Transitions.Tests;

/// <summary>Coverage for <see cref="TransitionsPlugin"/>.</summary>
public class TransitionsPluginTests
{
    /// <summary>Minimum script length.</summary>
    private const int MinimumScriptLength = 2000;

    /// <summary>Generated browser configuration round-trips enabled selectors, strategy, animation, and delay.</summary>
    /// <param name="cancellationToken">Cancellation for generating router options.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RouterConfigMatchesTheOptionsModel(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, 12], Gen.Int, Gen.Int[0, 2], Gen.Bool, Gen.Bool)
            .Sample(
                (label, delay, strategy, animate, enable) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var contentSelector = $"[data-id=\"{label}; Café & 50%%3B\"]";
                    var navSelector = $"#nav-{label}";
                    var ignoreSelector = $"[data-skip=\"{label};other\"]";
                    var options = TransitionsOptions.Default
                        .WithContentSelector(Encoding.UTF8.GetBytes(contentSelector))
                        .WithNavSelector(Encoding.UTF8.GetBytes(navSelector))
                        .WithIgnoreSelector(Encoding.UTF8.GetBytes(ignoreSelector))
                        .WithPrefetch((PrefetchStrategy)strategy)
                        .WithPrefetchDelay(delay)
                        .WithAnimation(animate ? TransitionAnimation.Fade : TransitionAnimation.None);
                    var plugin = new TransitionsPlugin(enable ? options : options.Disable());
                    ArrayBufferWriter<byte> sink = new();
                    plugin.WriteHeadExtra(sink);
                    if (!enable)
                    {
                        return plugin.StaticAssets.Length == 0 && sink.WrittenCount == 0;
                    }

                    var html = Encoding.UTF8.GetString(sink.WrittenSpan);
                    var end = html.IndexOf('>', StringComparison.Ordinal);
                    var meta = XElement.Parse($"{html[..end]}/>");
                    var assignments = meta.Attribute("content")!.Value.Split(';');
                    Dictionary<string, string> values = [with(assignments.Length, StringComparer.Ordinal)];
                    for (var i = 0; i < assignments.Length; i++)
                    {
                        var pair = assignments[i];
                        var equals = pair.IndexOf('=', StringComparison.Ordinal);
                        values.Add(pair[..equals], Uri.UnescapeDataString(pair[(equals + 1)..]));
                    }

                    var prefetch = strategy switch { 0 => "off", 1 => "hover", _ => "viewport" };

                    return plugin.StaticAssets.Length == 1 && values.Count == 6
                        && values["content"] == contentSelector && values["nav"] == navSelector && values["ignore"] == ignoreSelector
                        && values["prefetch"] == prefetch && values["animation"] == (animate ? "fade" : "none")
                        && int.Parse(values["delay"], CultureInfo.InvariantCulture) == delay;
                },
                seed: "0000007mYRGG",
                iter: 256,
                threads: 1);

    /// <summary>The default plugin ships the router script asset and emits the config meta + script tag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultEmitsAssetAndHeadExtra()
    {
        var plugin = new TransitionsPlugin();
        await Assert.That(plugin.Name.SequenceEqual("transitions"u8)).IsTrue();

        var assets = plugin.StaticAssets;
        await Assert.That(assets.Length).IsEqualTo(1);
        await Assert.That(assets[0].Path.Value).IsEqualTo("assets/javascripts/nstd-router.js");
        await Assert.That(assets[0].Bytes.Length).IsGreaterThan(MinimumScriptLength);

        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        var head = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(head).Contains("<meta name=\"nstd:router\" content=\"");
        await Assert.That(head).Contains("prefetch=hover");
        await Assert.That(head).Contains("animation=fade");
        await Assert.That(head).Contains("delay=80");

        // The default content selector uses single quotes, so it survives unescaped in the double-quoted attribute.
        await Assert.That(head).Contains("content=[data-md-component='content']");
        await Assert.That(head).Contains("<script src=\"/assets/javascripts/nstd-router.js\" defer></script>");
    }

    /// <summary>Custom options are reflected in the emitted config meta tag, and <c>&amp;</c>, <c>"</c>, <c>%</c>, and <c>;</c> in selectors are escaped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CustomOptionsReflectedAndEscaped()
    {
        var plugin = new TransitionsPlugin(TransitionsOptions.Default
            .WithContentSelector("[data-x=\"y&z;100%\"]"u8)
            .WithNavSelector(".side"u8)
            .WithPrefetch(PrefetchStrategy.Off)
            .WithAnimation(TransitionAnimation.None));
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        var head = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(head).Contains("content=[data-x=&quot;y&amp;z%3B100%25&quot;]");
        await Assert.That(head).Contains("nav=.side");
        await Assert.That(head).Contains("prefetch=off");
        await Assert.That(head).Contains("animation=none");

        var viewportPlugin = new TransitionsPlugin(TransitionsOptions.Default.WithPrefetch(PrefetchStrategy.Viewport));
        ArrayBufferWriter<byte> viewportSink = new();
        viewportPlugin.WriteHeadExtra(viewportSink);
        await Assert.That(Encoding.UTF8.GetString(viewportSink.WrittenSpan)).Contains("prefetch=viewport");
    }

    /// <summary>A disabled plugin contributes nothing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DisabledContributesNothing()
    {
        var plugin = new TransitionsPlugin(TransitionsOptions.Default.Disable());
        await Assert.That(plugin.StaticAssets.Length).IsEqualTo(0);
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        await Assert.That(sink.WrittenCount).IsEqualTo(0);
    }
}
