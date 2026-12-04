// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;

namespace NuStreamDocs.Fonts.Tests;

/// <summary>Coverage for <see cref="Woff2Reader"/>.</summary>
public class Woff2ReaderTests
{
    /// <summary>Expected units per em in the fixture.</summary>
    private const int UnitsPerEm = 2048;

    /// <summary>Expected ascender in the fixture.</summary>
    private const int Ascender = 1900;

    /// <summary>Expected descender in the fixture.</summary>
    private const int Descender = -500;

    /// <summary>Height of the fixture's lowercase x.</summary>
    private const int XHeight = 1082;

    /// <summary>Expected cap height in the fixture.</summary>
    private const int CapHeight = 1462;

    /// <summary>Length of the fixed WOFF2 header.</summary>
    private const int HeaderLength = 48;

    /// <summary>Location of the table count in the WOFF2 header.</summary>
    private const int TableCountOffset = 12;

    /// <summary>A woff2 wrapping the same tables yields the same metrics as the equivalent sfnt.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsStubWoff2MetricsMatchingSfnt()
    {
        var woff2 = StubFont.BuildWoff2(UnitsPerEm, Ascender, Descender, 0, XHeight, CapHeight);
        var fromWoff2 = Woff2Reader.TryRead(woff2);
        var fromSfnt = SfntTableReader.TryRead(StubFont.BuildSfnt(UnitsPerEm, Ascender, Descender, 0, XHeight, CapHeight));
        await Assert.That(fromWoff2.HasValue).IsTrue();
        await Assert.That(fromWoff2).IsEqualTo(fromSfnt);
        await Assert.That(fromWoff2!.Value.UnitsPerEm).IsEqualTo(UnitsPerEm);
        await Assert.That(fromWoff2.Value.Ascender).IsEqualTo(Ascender);
        await Assert.That(fromWoff2.Value.CapHeight).IsEqualTo(CapHeight);
    }

    /// <summary>Garbage bytes yield <see langword="null"/> rather than throwing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GarbageReturnsNull()
    {
        await Assert.That(Woff2Reader.TryRead("\u0001\u0002\u0003\u0004\u0005\u0006\u0007\u0008"u8)).IsNull();
        await Assert.That(Woff2Reader.TryRead([])).IsNull();
    }

    /// <summary>Every truncated prefix of a valid fixture is safely rejected.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task TruncatedPrefixesReturnNoMetrics()
    {
        var font = StubFont.BuildWoff2(UnitsPerEm, Ascender, Descender, 0, XHeight, CapHeight);
        for (var length = 0; length < font.Length; length++)
        {
            await Assert.That(Woff2Reader.TryRead(font.AsSpan(0, length))).IsNull().Because($"fixture prefix length {length}");
        }

        await Assert.That(FontMetricsReader.Read(font)).IsNotNull();
    }

    /// <summary>Renaming an optional table does not change the other decoded metrics.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task MissingOs2TableDoesNotInvalidateVerticalMetrics()
    {
        const byte NameTableIndex = 5;
        var font = StubFont.BuildWoff2(UnitsPerEm, Ascender, Descender, 0, XHeight, CapHeight);
        font[HeaderLength] = NameTableIndex;
        await Assert.That(Woff2Reader.TryRead(font)).IsEqualTo(new FontMetrics(UnitsPerEm, Ascender, Descender, 0, 0, 0));
    }

    /// <summary>A Brotli block shorter than its directory declaration does not produce metrics.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task DecodedTableBlockMustMatchItsDeclaredLength()
    {
        const int FirstTableLengthOffset = HeaderLength + 1;
        var font = StubFont.BuildWoff2(UnitsPerEm, Ascender, Descender, 0, XHeight, CapHeight);
        font[FirstTableLengthOffset]++;
        await Assert.That(Woff2Reader.TryRead(font)).IsNull();
    }

    /// <summary>Malformed directory entries fail before a compressed table block is opened.</summary>
    /// <param name="tableCount">Number of entries claimed by the header.</param>
    /// <param name="hexDirectory">Hex-encoded directory entry.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(1, "")]
    [Arguments(1, "3F0000")]
    [Arguments(1, "0180")]
    [Arguments(1, "018181818181")]
    [Arguments(1, "0190FFFFFFFF00")]
    [Arguments(1, "018880808000")]
    [Arguments(1, "4100")]
    [Arguments(1, "410080")]
    [Arguments(1, "0A00")]
    [Arguments(2, "018480808000028480808000")]
    public async Task MalformedTableDirectoriesReturnNoMetrics(int tableCount, string hexDirectory)
    {
        var directory = Convert.FromHexString(hexDirectory);
        var bytes = new byte[HeaderLength + directory.Length];
        "wOF2"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(TableCountOffset), (ushort)tableCount);
        directory.CopyTo(bytes.AsSpan(HeaderLength));
        await Assert.That(Woff2Reader.TryRead(bytes)).IsNull();
    }
}
