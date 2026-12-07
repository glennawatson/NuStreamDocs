// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using CsCheck;
using NuStreamDocs.Common;

namespace NuStreamDocs.Tests;

/// <summary>Branch-coverage tests for the async UTF-8 line reader.</summary>
public class Utf8LineReaderTests
{
    /// <summary>Long Line Kibibytes used by the test cases.</summary>
    private const int LongLineKibibytes = 32;

    /// <summary>Bytes Per Kibibyte used by the test cases.</summary>
    private const int BytesPerKibibyte = 1024;

    /// <summary>Expected Line Count used by the test cases.</summary>
    private const int ExpectedLineCount = 2;

    /// <summary>Nonseekable reads retain every Unicode line, including lines that span buffer refills.</summary>
    /// <param name="cancellationToken">Cancels stream reads.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedForwardOnlyReadsPreserveLineBoundaries(CancellationToken cancellationToken)
    {
        const int Samples = 40;
        const int MaxLines = 9;
        const int MaxPadding = 10_000;
        await Gen.Select(Gen.Int[0, MaxPadding].Array[1, MaxLines], Gen.Bool).SampleAsync(
            async (lengths, crlf) =>
            {
                var model = new string[lengths.Length];
                for (var i = 0; i < model.Length; i++)
                {
                    model[i] = $"{new string('é', lengths[i])}🎶{i}";
                }

                var text = string.Join(crlf ? "\r\n" : "\n", model);
                await using var stream = new ForwardOnlyStream(Encoding.UTF8.GetBytes(text));
                var lines = await ReadAll(stream, cancellationToken);
                await Assert.That(lines.AsSpan().SequenceEqual(model)).IsTrue();
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>LF and CR-LF terminators are both stripped from the returned slice.</summary>
    /// <param name="source">Source text.</param>
    /// <param name="expected">Expected concatenation of returned lines, separated by '|'.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("a\nb\nc\n", "a|b|c")]
    [Arguments("a\r\nb\r\nc\r\n", "a|b|c")]
    [Arguments("a\nb\r\nc", "a|b|c")]
    [Arguments("", "")]
    [Arguments("only-line", "only-line")]
    [Arguments("\n", "")]
    public async Task LineSeparatorShapes(string source, string expected)
    {
        var actual = string.Join('|', await ReadAll(source));
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>A line longer than the initial buffer triggers buffer growth.</summary>
    /// <param name="cancellationToken">Cancellation for the line reads.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LongLineGrowsBuffer(CancellationToken cancellationToken)
    {
        string longLine = new('x', LongLineKibibytes * BytesPerKibibyte);
        await using var stream = new LengthlessStream(Encoding.UTF8.GetBytes($"{longLine}\nshort\n"));
        var lines = await ReadAll(stream, cancellationToken);
        await Assert.That(lines.Length).IsEqualTo(ExpectedLineCount);
        await Assert.That(lines[0].Length).IsEqualTo(LongLineKibibytes * BytesPerKibibyte);
        await Assert.That(lines[1]).IsEqualTo("short");
    }

    /// <summary>A forward-only stream does not need to report a length.</summary>
    /// <param name="cancellationToken">Cancellation for the line reads.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NonSeekableStreamUsesTheFallbackCapacity(CancellationToken cancellationToken)
    {
        await using var stream = new ForwardOnlyStream([.. "line\n"u8]);

        var lines = await ReadAll(stream, cancellationToken);

        await Assert.That(lines.Length).IsEqualTo(1);
        await Assert.That(lines[0]).IsEqualTo("line");
    }

    /// <summary>Reads a line from a seekable stream whose size exceeds the trusted initial capacity.</summary>
    /// <param name="cancellationToken">Cancellation for the stream read.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LargeLengthHintDoesNotAffectFirstLine(CancellationToken cancellationToken)
    {
        const int LargeInputSize = 2 * 1024 * 1024;
        var input = new byte[LargeInputSize];
        "a\n"u8.CopyTo(input);
        await using MemoryStream stream = new(input);
        using Utf8LineReader reader = new(stream, true);

        var (hasLine, line) = await reader.TryReadLineAsync(cancellationToken);

        await Assert.That(hasLine).IsTrue();
        await Assert.That(line.Span.SequenceEqual("a"u8)).IsTrue();
    }

    /// <summary>Disposing without leaveOpen disposes the underlying stream.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DisposeOwnedStreamDisposesIt()
    {
        MemoryStream stream = new([.. "a\n"u8]);
        using (new Utf8LineReader(stream, false))
        {
            // ctor only
        }

        await Assert.That(stream.ReadByte).Throws<ObjectDisposedException>();
    }

    /// <summary>LeaveOpen keeps the underlying stream usable after the reader disposes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LeaveOpenKeepsStreamAlive()
    {
        await using MemoryStream stream = new([.. "a\n"u8]);
        var reader = new Utf8LineReader(stream, true);
        reader.Dispose();
        reader.Dispose();

        await Assert.That(stream.CanRead).IsTrue();
    }

    /// <summary>Reads every line from <paramref name="source"/> via Utf8LineReader.</summary>
    /// <param name="source">UTF-8 source text.</param>
    /// <returns>Decoded lines.</returns>
    private static async Task<string[]> ReadAll(string source)
    {
        await using MemoryStream stream = new(Encoding.UTF8.GetBytes(source));
        return await ReadAll(stream, CancellationToken.None);
    }

    /// <summary>Reads every available line from a stream.</summary>
    /// <param name="stream">Source stream.</param>
    /// <param name="cancellationToken">Cancellation for the line reads.</param>
    /// <returns>Decoded lines.</returns>
    private static async Task<string[]> ReadAll(Stream stream, CancellationToken cancellationToken)
    {
        using Utf8LineReader reader = new(stream, true);
        List<string> lines = [];
        while (true)
        {
            var (hasLine, line) = await reader.TryReadLineAsync(cancellationToken);
            if (!hasLine)
            {
                break;
            }

            lines.Add(Encoding.UTF8.GetString(line.Span));
        }

        return [.. lines];
    }

    /// <summary>A seekable stream that cannot provide its length up front.</summary>
    /// <param name="bytes">Source bytes.</param>
    [System.Diagnostics.DebuggerDisplay("Lengthless stream: {CanRead}")]
    private sealed class LengthlessStream(byte[] bytes) : MemoryStream(bytes, false)
    {
        /// <inheritdoc/>
        public override long Length => throw new NotSupportedException("The stream cannot report its length.");
    }

    /// <summary>Models a stream with no seek or length capability.</summary>
    /// <param name="bytes">Source bytes.</param>
    [System.Diagnostics.DebuggerDisplay("Forward-only stream: {CanRead}")]
    private sealed class ForwardOnlyStream(byte[] bytes) : MemoryStream(bytes, false)
    {
        /// <inheritdoc/>
        public override bool CanSeek => false;

        /// <inheritdoc/>
        public override long Length => throw new InvalidOperationException("A caller must not ask a forward-only stream for its length.");
    }
}
