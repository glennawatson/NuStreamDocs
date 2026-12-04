// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using System.Text.Json;
using NuStreamDocs.Common;

namespace NuStreamDocs.Tests;

/// <summary>Checks byte snapshots from contiguous and segmented JSON inputs.</summary>
public class Utf8JsonSnapshotTests
{
    /// <summary>Copies a string token that straddles two sequence segments.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CopiesBothSegmentsOfAStringToken()
    {
        JsonSegment first = new("\"ca"u8.ToArray());
        var last = first.Append("fé\""u8.ToArray());
        ReadOnlySequence<byte> sequence = new(first, 0, last, last.Memory.Length);
        Utf8JsonReader reader = new(sequence);
        var read = reader.Read();
        var segmented = reader.HasValueSequence;
        var result = reader.CopyStringValueBytes();

        await Assert.That(read).IsTrue();
        await Assert.That(segmented).IsTrue();
        await Assert.That(result.AsSpan().SequenceEqual("café"u8)).IsTrue();
    }

    /// <summary>Distinguishes missing arrays from string arrays with non-string entries.</summary>
    /// <param name="json">JSON input.</param>
    /// <param name="expected">Expected joined UTF-8 values.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("", "")]
    [Arguments("null", "")]
    [Arguments("[\"first\",1,\"last\"]", "first,last")]
    [Arguments("[\"\\u0061\"]", "a")]
    public async Task ArraySnapshotsDecodeStringValues(string json, string expected)
    {
        Utf8JsonReader reader = new(Encoding.UTF8.GetBytes(json), json.Length != 0, default);
        var bytes = reader.ReadStringArrayAsBytes();
        var actual = string.Join(',', Array.ConvertAll(bytes, Encoding.UTF8.GetString));
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>Decodes small and large escaped values even when an escape crosses a segment boundary.</summary>
    /// <param name="length">Number of Unicode scalars in the JSON value.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(16)]
    [Arguments(300)]
    public async Task DecodesSegmentedEscapes(int length)
    {
        const int SplitPosition = 5;
        var escaped = string.Concat(Enumerable.Repeat("\\u03b2", length));
        var json = Encoding.UTF8.GetBytes($"[\"{escaped}\"]");
        JsonSegment first = new(json.AsMemory(0, SplitPosition));
        var last = first.Append(json.AsMemory(SplitPosition));
        ReadOnlySequence<byte> sequence = new(first, 0, last, last.Memory.Length);
        Utf8JsonReader reader = new(sequence);
        var values = reader.ReadStringArrayAsBytes();
        var endedOnArray = reader.TokenType == JsonTokenType.EndArray;

        await Assert.That(values.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(values[0])).IsEqualTo(new('β', length));
        await Assert.That(endedOnArray).IsTrue();
    }

    /// <summary>Returns the completed values so far when a non-final JSON fragment ends inside an array.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsCompletedValuesFromPartialArray()
    {
        Utf8JsonReader reader = new("[\"complete\""u8, false, default);
        var values = reader.ReadStringArrayAsBytes();

        await Assert.That(values.Length).IsEqualTo(1);
        await Assert.That(values[0].AsSpan().SequenceEqual("complete"u8)).IsTrue();
    }

    /// <summary>A segment whose successor can be initialized for a segmented reader test.</summary>
    [System.Diagnostics.DebuggerDisplay("{Memory.Length} bytes")]
    private sealed class JsonSegment : ReadOnlySequenceSegment<byte>
    {
        /// <summary>Initializes a new instance of the <see cref="JsonSegment"/> class.</summary>
        /// <param name="memory">Bytes in this segment.</param>
        public JsonSegment(ReadOnlyMemory<byte> memory) => Memory = memory;

        /// <summary>Adds a second segment and returns it as the sequence end.</summary>
        /// <param name="next">Bytes following this segment.</param>
        /// <returns>The appended segment.</returns>
        public JsonSegment Append(ReadOnlyMemory<byte> next)
        {
            JsonSegment last = new(next) { RunningIndex = RunningIndex + Memory.Length };
            Next = last;
            return last;
        }
    }
}
