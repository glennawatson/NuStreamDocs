// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Reflection;
using System.Text;
using NuStreamDocs.Plugins.ExtraAssets;

namespace NuStreamDocs.Tests;

/// <summary>Tests for the EmbeddedResourceReader helper used by ExtraAssetsPlugin.</summary>
public class EmbeddedResourceReaderTests
{
    /// <summary>Site filename for test script resources.</summary>
    private const string OutputScriptName = "out.js";

    /// <summary>A known embedded resource is read back as the original UTF-8 bytes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsKnownResource()
    {
        var source = ExtraAssetSource.Embedded(
            typeof(EmbeddedResourceReaderTests).Assembly,
            "NuStreamDocs.Tests.sample.txt",
            "sample.txt");
        var bytes = EmbeddedResourceReader.Read(source);
        await Assert.That(Encoding.UTF8.GetString(bytes)).IsEqualTo("hello-from-embedded");
    }

    /// <summary>A missing resource throws <see cref="InvalidOperationException"/>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MissingResourceThrows()
    {
        var source = ExtraAssetSource.Embedded(
            typeof(EmbeddedResourceReaderTests).Assembly,
            "NuStreamDocs.Tests.does-not-exist.txt",
            "missing.txt");
        await Assert.That(() => EmbeddedResourceReader.Read(source)).Throws<InvalidOperationException>();
    }

    /// <summary>Repeated reads of the same resource produce equal byte arrays.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RepeatedReadsAreStable()
    {
        var source = ExtraAssetSource.Embedded(
            typeof(EmbeddedResourceReaderTests).Assembly,
            "NuStreamDocs.Tests.sample.txt",
            "sample.txt");
        var first = EmbeddedResourceReader.Read(source);
        var second = EmbeddedResourceReader.Read(source);
        await Assert.That(first.AsSpan().SequenceEqual(second)).IsTrue();
    }

    /// <summary>A resource truncated before its declared end must not publish padded bytes.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task TruncatedResourceCannotBePublished()
    {
        const int AdvertisedLength = 12;
        var assembly = new ResourceAssembly([.. "payload"u8], AdvertisedLength);
        var source = ExtraAssetSource.Embedded(assembly, "resource.js", OutputScriptName);

        await Assert.That(() => EmbeddedResourceReader.Read(source)).Throws<EndOfStreamException>();
    }

    /// <summary>A missing resource diagnostic is defined even without an assembly display name.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task MissingResourceReportsAnUnnamedAssembly()
    {
        var source = ExtraAssetSource.Embedded(new ResourceAssembly(null, 0), "missing.js", OutputScriptName);
        var exception = await Assert.That(() => EmbeddedResourceReader.Read(source)).Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).IsEqualTo("Embedded resource 'missing.js' not found in ''.");
    }

    /// <summary>A failed resource read preserves the previous head and assets and can be retried.</summary>
    /// <param name="cancellationToken">Cancellation for asset configuration.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ConfigurePreservesPublishedAssetsOnTruncationAndRetries(CancellationToken cancellationToken)
    {
        const int AssetsAfterRetry = 2;
        var payload = "export {};"u8.ToArray();
        var assembly = new ResourceAssembly(payload, payload.Length + 1);
        ExtraAssetsPlugin plugin = new();
        plugin.AddCss(ExtraAssetSource.Inline("theme.css", [.. "body{}"u8]));
        await plugin.ConfigureAsync(default, cancellationToken);

        ArrayBufferWriter<byte> writer = new();
        plugin.WriteHeadExtra(writer);
        var originalHead = Encoding.UTF8.GetString(writer.WrittenSpan);
        plugin.AddJs(ExtraAssetSource.Embedded(assembly, "resource.js", OutputScriptName));
        await Assert.That(async () => await plugin.ConfigureAsync(default, cancellationToken)).Throws<EndOfStreamException>();

        writer.ResetWrittenCount();
        plugin.WriteHeadExtra(writer);
        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo(originalHead);
        await Assert.That(plugin.StaticAssets.Length).IsEqualTo(1);

        assembly.DeclaredLength = payload.Length;
        await plugin.ConfigureAsync(default, cancellationToken);
        var assets = plugin.StaticAssets;
        await Assert.That(assets.Length).IsEqualTo(AssetsAfterRetry);
        await Assert.That(assets[1].Bytes.AsSpan().SequenceEqual(payload)).IsTrue();
    }

    /// <summary>Exposes an optional test resource without a runtime assembly name.</summary>
    /// <param name="payload">Bytes available to read, or null for a missing resource.</param>
    /// <param name="declaredLength">Initial length exposed by the resource.</param>
    private sealed class ResourceAssembly(byte[]? payload, int declaredLength) : Assembly
    {
        /// <summary>Gets or sets the resource length advertised to the caller.</summary>
        internal int DeclaredLength { get; set; } = declaredLength;

        /// <inheritdoc/>
        public override Stream? GetManifestResourceStream(string name) => payload is null ? null : new TruncatedStream(payload, DeclaredLength);

        /// <inheritdoc/>
        public override AssemblyName GetName() => new();
    }

    /// <summary>Simulates a resource cut short before its reported end.</summary>
    /// <param name="payload">Bytes actually available.</param>
    /// <param name="reportedLength">Untruncated length reported by the stream.</param>
    private sealed class TruncatedStream(byte[] payload, int reportedLength) : MemoryStream(payload)
    {
        /// <inheritdoc/>
        public override long Length => reportedLength;

        /// <inheritdoc/>
        public override int Read(Span<byte> buffer)
        {
            const int MaxChunk = 2;
            return base.Read(buffer[..Math.Min(MaxChunk, buffer.Length)]);
        }
    }
}
