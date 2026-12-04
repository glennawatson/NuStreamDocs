// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;

namespace NuStreamDocs.Config.MkDocs.Tests;

/// <summary>Verifies the default stream adapter for readers that only implement the span contract.</summary>
public sealed class ConfigReaderDefaultsTests
{
    /// <summary>Sample size below the default buffer capacity.</summary>
    private const int SmallInput = 31;

    /// <summary>Sample size requiring growth when length is unknown.</summary>
    private const int GrowingInput = 16 * 1024;

    /// <summary>Sample size above the adapter's initial allocation cap.</summary>
    private const int LargeInput = (1024 * 1024) + 1;

    /// <summary>Determines how the fixture reports its length.</summary>
    public enum LengthMode
    {
        /// <summary>Supports seeking and reports the length.</summary>
        Known = 0,

        /// <summary>Does not support seeking.</summary>
        Unseekable = 1,

        /// <summary>Claims to support seeking but does not expose a length.</summary>
        Unsupported = 2,
    }

    /// <summary>Reads complete input whether or not a stream supplies a reliable size.</summary>
    /// <param name="length">Length of the test document.</param>
    /// <param name="mode">How the stream reports its length.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(0, LengthMode.Known)]
    [Arguments(SmallInput, LengthMode.Known)]
    [Arguments(GrowingInput, LengthMode.Unseekable)]
    [Arguments(SmallInput, LengthMode.Unsupported)]
    [Arguments(LargeInput, LengthMode.Known)]
    public async Task DefaultStreamAdapterReadsCompleteInput(
        int length,
        LengthMode mode,
        CancellationToken cancellationToken)
    {
        var payload = new byte[length];
        payload.AsSpan().Fill((byte)'x');
        await using var stream = new ConfigStream(payload, mode);

        var result = await ((IConfigReader)new SpanReader()).ReadAsync(stream, cancellationToken);

        await Assert.That(result.SiteName.Length).IsEqualTo(length);
        await Assert.That(result.SiteName.AsSpan().IndexOfAnyExcept('x')).IsEqualTo(-1);
    }

    /// <summary>A format adapter whose span reader preserves all source bytes for the assertion.</summary>
    private sealed class SpanReader : IConfigReader
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> FormatName => "test"u8;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool RecognizesExtension(ReadOnlySpan<char> extension) => extension.SequenceEqual(".test");

        /// <inheritdoc/>
        public MkDocsConfig Read(ReadOnlySpan<byte> utf8Source) => new(Encoding.UTF8.GetString(utf8Source), null, "test");
    }

    /// <summary>Memory-backed stream that can report an unknown or unavailable length.</summary>
    /// <param name="bytes">Document contents.</param>
    /// <param name="mode">Length reporting behavior.</param>
    private sealed class ConfigStream(byte[] bytes, LengthMode mode) : MemoryStream(bytes, false)
    {
        /// <inheritdoc/>
        public override bool CanSeek => mode != LengthMode.Unseekable;

        /// <inheritdoc/>
        public override long Length => mode == LengthMode.Known ? base.Length : throw new NotSupportedException();
    }
}
