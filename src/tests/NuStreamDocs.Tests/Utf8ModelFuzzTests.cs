// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;

namespace NuStreamDocs.Tests;

/// <summary>Compares the shared UTF-8 encoders and writers with the platform encoder.</summary>
public class Utf8ModelFuzzTests
{
    /// <summary>Number of generated cases per property.</summary>
    private const int Samples = 256;

    /// <summary>Maximum length of an input UTF-16 string.</summary>
    private const int TextLength = 48;

    /// <summary>Encoding appends a requested ASCII byte only when it is missing.</summary>
    [Test]
    public void EncodingPreservesTextAndEnsuresOneRequiredSuffix()
    {
        const byte MaximumAscii = 0x7f;
        var utf16 = Gen.String[Gen.Char[char.MinValue, char.MaxValue], 0, TextLength];
        Gen.Select(utf16, Gen.Byte[0, MaximumAscii], Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (text, suffix, includeSuffix, omitText) = sample;
                    var suffixCharacter = (char)suffix;
                    var textWithSuffix = includeSuffix ? $"{text}{suffixCharacter}" : text;
                    var input = omitText ? null : textWithSuffix;
                    var expected = input?.EndsWith(suffixCharacter) is true ? input : $"{input}{suffixCharacter}";

                    return Utf8Encoder.EncodeWithTrailingAscii(input, suffix).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(expected))
                        && Utf8Encoder.Encode(input).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(input ?? string.Empty));
                },
                iter: Samples);
    }

    /// <summary>Array encoders preserve order, empty values, and the UTF-8 bytes of each input.</summary>
    [Test]
    public void EncodingArraysPreservesEachPosition()
    {
        const int MaximumEntries = 12;
        var encoded = Gen.String[Gen.Char[char.MinValue, char.MaxValue], 0, TextLength];
        Gen.Select(encoded.Array[0, MaximumEntries], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (items, omitArray) = sample;
                    var input = omitArray ? null : items;
                    var compat = omitArray ? null : Array.ConvertAll(items, ApiCompatString.FromString);
                    var encodedStrings = input.EncodeUtf8Array();
                    var encodedCompat = compat.EncodeUtf8Array();
                    var expectedCount = input?.Length ?? 0;
                    if (encodedStrings.Length != expectedCount || encodedCompat.Length != expectedCount)
                    {
                        return false;
                    }

                    for (var i = 0; i < expectedCount; i++)
                    {
                        var expected = Encoding.UTF8.GetBytes(items[i]);
                        if (!encodedStrings[i].AsSpan().SequenceEqual(expected) || !encodedCompat[i].AsSpan().SequenceEqual(expected))
                        {
                            return false;
                        }
                    }

                    return true;
                },
                iter: Samples);
    }

    /// <summary>Successive writer calls preserve the byte layout and invariant integer digits.</summary>
    [Test]
    public void WriterAppendsTextBytesAndInvariantDigitsInOrder()
    {
        var text = Gen.String[Gen.Char[char.MinValue, char.MaxValue], 0, TextLength];
        Gen.Select(text, Gen.Byte.Array[0, TextLength], Gen.Byte, Gen.Int)
            .Sample(
                static sample =>
                {
                    var (utf16, raw, marker, number) = sample;
                    ArrayBufferWriter<byte> output = new();
                    Utf8StringWriter.Write(output, utf16);
                    Utf8StringWriter.WriteByte(output, marker);
                    Utf8StringWriter.Write(output, raw);
                    Utf8StringWriter.WriteInt32(output, number);

                    byte[] expected = [.. Encoding.UTF8.GetBytes(utf16), marker, .. raw, .. Encoding.UTF8.GetBytes(number.ToString(CultureInfo.InvariantCulture))];
                    return output.WrittenSpan.SequenceEqual(expected);
                },
                iter: Samples);
    }

    /// <summary>Rejects a multi-byte UTF-8 lead byte as an ASCII suffix.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SuffixMustBeAscii()
    {
        const byte MultiByteLead = 0xc2;
        await Assert.That(static () => Utf8Encoder.EncodeWithTrailingAscii("text", MultiByteLead)).Throws<ArgumentOutOfRangeException>();
    }

    /// <summary>Writes the longest possible signed decimal field without truncation.</summary>
    /// <param name="number">Integer boundary value.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(int.MinValue)]
    [Arguments(int.MaxValue)]
    [Arguments(0)]
    public async Task WriterHandlesIntegerExtremes(int number)
    {
        ArrayBufferWriter<byte> writer = new();
        Utf8StringWriter.WriteInt32(writer, number);
        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo(number.ToString(CultureInfo.InvariantCulture));
    }
}
