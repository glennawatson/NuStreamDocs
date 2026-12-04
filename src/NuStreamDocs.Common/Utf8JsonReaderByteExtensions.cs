// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text.Json;

namespace NuStreamDocs.Common;

/// <summary>UTF-8 byte snapshot helpers for <see cref="Utf8JsonReader"/>.</summary>
public static class Utf8JsonReaderByteExtensions
{
    /// <summary>Initial capacity for short JSON string arrays.</summary>
    private const int InitialArrayCapacity = 4;

    /// <summary>Largest escaped token decoded with stack storage.</summary>
    private const int StackDecodeLimit = 256;

    /// <summary>Extension members for <c>Utf8JsonReader</c>.</summary>
    /// <param name="reader"></param>
    extension(ref Utf8JsonReader reader)
    {
        /// <summary>Copies the raw UTF-8 bytes of the current string token, including any escape sequences.</summary>
        /// <returns>A copy of the token's UTF-8 bytes without the outer quotes.</returns>
        public byte[] CopyStringValueBytes() =>
            reader.HasValueSequence ? CopySequence(reader.ValueSequence) : reader.ValueSpan.ToArray();

        /// <summary>Reads decoded string values from a JSON array, advancing to its closing bracket.</summary>
        /// <returns>One UTF-8 byte array per string value, or an empty array when the next token is not an array start.</returns>
        public byte[][] ReadStringArrayAsBytes()
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
            {
                return [];
            }

            List<byte[]> values = [with(InitialArrayCapacity)];
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType == JsonTokenType.String)
                {
                    values.Add(reader.ValueIsEscaped ? DecodeStringValue(ref reader) : reader.CopyStringValueBytes());
                }
            }

            return [.. values];
        }
    }

    /// <summary>Decodes an escaped JSON string token to UTF-8.</summary>
    /// <param name="reader">Reader positioned on the string token.</param>
    /// <returns>A snapshot of the decoded bytes.</returns>
    internal static byte[] DecodeStringValue(ref Utf8JsonReader reader)
    {
        var capacity = reader.HasValueSequence ? checked((int)reader.ValueSequence.Length) : reader.ValueSpan.Length;
        byte[]? rented = null;
        Span<byte> scratch = capacity <= StackDecodeLimit ? stackalloc byte[capacity] : (rented = ArrayPool<byte>.Shared.Rent(capacity));
        try
        {
            var written = reader.CopyString(scratch);
            return scratch[..written].ToArray();
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <summary>Copies a multi-segment <see cref="ReadOnlySequence{T}"/> into a single right-sized array.</summary>
    /// <param name="sequence">Source sequence.</param>
    /// <returns>The copied bytes.</returns>
    private static byte[] CopySequence(in ReadOnlySequence<byte> sequence)
    {
        var buffer = new byte[sequence.Length];
        sequence.CopyTo(buffer);
        return buffer;
    }
}
