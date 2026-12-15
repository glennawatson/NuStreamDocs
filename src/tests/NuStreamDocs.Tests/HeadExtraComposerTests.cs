// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;
using NuStreamDocs.Plugins.ExtraAssets;

namespace NuStreamDocs.Tests;

/// <summary>Tests the head fragments contributed by registered providers.</summary>
public class HeadExtraComposerTests
{
    /// <summary>Plugins without head markup do not add content to the page head.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task MissingAndEmptyProvidersProduceNoMarkup()
    {
        var output = HeadExtraComposer.Compose([new PassivePlugin(), new HeadFragment(string.Empty)]);
        await Assert.That(output.Length).IsEqualTo(0);
    }

    /// <summary>A duplicate preconnect does not change the first provider's line ending.</summary>
    /// <param name="firstTerminator">Terminator after the first provider's tag.</param>
    /// <param name="duplicateTerminator">Terminator after the duplicate tag.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("", "\n")]
    [Arguments("\n", "\r\n")]
    [Arguments("\r\n", "")]
    public async Task EquivalentPreconnectLinesAreDeduplicated(string firstTerminator, string duplicateTerminator)
    {
        const string Preconnect = "<link rel=\"preconnect\" href=\"https://static.example.test\">";
        var expected = Preconnect + firstTerminator;
        var actual = HeadExtraComposer.Compose([new HeadFragment(expected), new HeadFragment(Preconnect + duplicateTerminator)]);

        await Assert.That(Encoding.UTF8.GetString(actual)).IsEqualTo(expected);
    }

    /// <summary>Only identical preconnect tags fold; other provider content keeps its order and spelling.</summary>
    /// <param name="cancellationToken">Cancellation for the generated cases.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task GeneratedProvidersFoldOnlyIdenticalPreconnects(CancellationToken cancellationToken)
    {
        const int MaximumLabelLength = 24;
        const int Samples = 128;
        var hostNames = Gen.String[Gen.Char['a', 'z'], 1, MaximumLabelLength];
        var endings = Gen.OneOf(string.Empty, "\n", "\r\n");
        await Gen.Select(hostNames, endings, endings).SampleAsync(
            async (host, firstEnding, otherEnding) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var tag = $"<link rel=\"preconnect\" href=\"https://{host}.example.test\">";
                var withCrossOrigin = $"<link rel=\"preconnect\" href=\"https://{host}.example.test\" crossorigin>";
                var other = $"<meta name=\"origin\" content=\"{host}\">\n";
                var first = tag + firstEnding;
                var distinct = withCrossOrigin + otherEnding;
                var actual = HeadExtraComposer.Compose(
                    [new HeadFragment(first), new HeadFragment(tag + otherEnding), new HeadFragment(other), new HeadFragment(distinct), new HeadFragment(other)]);

                await Assert.That(Encoding.UTF8.GetString(actual)).IsEqualTo(first + other + distinct + other);
            },
            iter: Samples);
    }

    /// <summary>Caller-registered extra assets always render after built-in plugin head contributions.</summary>
    /// <param name="cancellationToken">Cancellation for asset configuration.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ExtraAssetsPluginEmitsAfterOtherHeadProviders(CancellationToken cancellationToken)
    {
        ExtraAssetsPlugin extra = new();
        extra.AddCss(ExtraAssetSource.Inline("override.css", [.. "body{}"u8]));
        await extra.ConfigureAsync(default, cancellationToken);

        var actual = Encoding.UTF8.GetString(
            HeadExtraComposer.Compose(
                [extra, new HeadFragment("<link rel=\"stylesheet\" href=\"/assets/extensions/components.css\">")]));

        var componentsAt = actual.IndexOf("components.css", StringComparison.Ordinal);
        var overrideAt = actual.IndexOf("override.css?v=", StringComparison.Ordinal);
        await Assert.That(componentsAt).IsGreaterThanOrEqualTo(0);
        await Assert.That(overrideAt).IsGreaterThan(componentsAt);
    }

    /// <summary>A provider contributing one prebuilt head fragment.</summary>
    /// <param name="html">Head markup.</param>
    private sealed class HeadFragment(string html) : IPlugin, IHeadExtraProvider
    {
        /// <summary>UTF-8 head markup written by the provider.</summary>
        private readonly byte[] _html = Encoding.UTF8.GetBytes(html);

        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "head-test"u8;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteHeadExtra(IBufferWriter<byte> writer) => writer.Write(_html);
    }

    /// <summary>A registered plugin without head content.</summary>
    private sealed class PassivePlugin : IPlugin
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "passive-test"u8;
    }
}
