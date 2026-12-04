// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;

namespace NuStreamDocs.Fonts.Tests;

/// <summary>Coverage for <see cref="SfntTableReader"/>.</summary>
public class SfntTableReaderTests
{
    /// <summary>Expected units per em in the fixture.</summary>
    private const int UnitsPerEm = 1000;

    /// <summary>Expected ascender in the fixture.</summary>
    private const int Ascender = 950;

    /// <summary>Expected descender in the fixture.</summary>
    private const int Descender = -250;

    /// <summary>Height of the fixture's lowercase x.</summary>
    private const int XHeight = 500;

    /// <summary>Expected cap height in the fixture.</summary>
    private const int CapHeight = 700;

    /// <summary>Offset of the first sfnt directory record.</summary>
    private const int Os2Record = 12;

    /// <summary>Offset of the font header record in the fixture.</summary>
    private const int HeadRecord = 28;

    /// <summary>Offset of the horizontal header record in the fixture.</summary>
    private const int HheaRecord = 44;

    /// <summary>Position of the table offset within each directory record.</summary>
    private const int RecordOffset = 8;

    /// <summary>Position of the table length within each directory record.</summary>
    private const int RecordLength = 12;

    /// <summary>Reads back the metrics written into a stub sfnt's head/hhea/OS-2 tables.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsStubSfntMetrics()
    {
        var sfnt = StubFont.BuildSfnt(UnitsPerEm, Ascender, Descender, 0, XHeight, CapHeight);
        var m = SfntTableReader.TryRead(sfnt);
        await Assert.That(m.HasValue).IsTrue();
        await Assert.That(m!.Value.UnitsPerEm).IsEqualTo(UnitsPerEm);
        await Assert.That(m.Value.Ascender).IsEqualTo(Ascender);
        await Assert.That(m.Value.Descender).IsEqualTo(Descender);
        await Assert.That(m.Value.LineGap).IsEqualTo(0);
        await Assert.That(m.Value.XHeight).IsEqualTo(XHeight);
        await Assert.That(m.Value.CapHeight).IsEqualTo(CapHeight);
    }

    /// <summary>Garbage bytes yield <see langword="null"/> rather than throwing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GarbageReturnsNull()
    {
        await Assert.That(SfntTableReader.TryRead("\u0001\u0002\u0003\u0004\u0005"u8)).IsNull();
        await Assert.That(SfntTableReader.TryRead([])).IsNull();
    }

    /// <summary>An invalid required table cannot produce metrics.</summary>
    /// <param name="record">Table directory record to damage.</param>
    /// <param name="field">Offset or length field in that record.</param>
    /// <param name="value">Malformed field value.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(HeadRecord, RecordOffset, uint.MaxValue)]
    [Arguments(HeadRecord, RecordLength, 4U)]
    [Arguments(HheaRecord, RecordLength, uint.MaxValue)]
    [Arguments(HheaRecord, RecordLength, 4U)]
    public async Task InvalidRequiredTableIsRejected(int record, int field, uint value)
    {
        var sfnt = StubFont.BuildSfnt(UnitsPerEm, Ascender, Descender, 0, XHeight, CapHeight);
        BinaryPrimitives.WriteUInt32BigEndian(sfnt.AsSpan(record + field), value);
        await Assert.That(FontMetricsReader.Read(sfnt)).IsNull();
    }

    /// <summary>An old or missing OS/2 table does not invalidate basic vertical metrics.</summary>
    /// <param name="removeTable">Whether the optional table is missing instead of an old version.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task LegacyOptionalTableLeavesHeightEstimatesUnset(bool removeTable)
    {
        var sfnt = StubFont.BuildSfnt(UnitsPerEm, Ascender, Descender, 0, XHeight, CapHeight);
        if (removeTable)
        {
            sfnt.AsSpan(Os2Record, sizeof(uint)).Clear();
        }
        else
        {
            var offset = BinaryPrimitives.ReadInt32BigEndian(sfnt.AsSpan(Os2Record + RecordOffset));
            BinaryPrimitives.WriteUInt16BigEndian(sfnt.AsSpan(offset), 1);
        }

        await Assert.That(FontMetricsReader.Read(sfnt)).IsEqualTo(new FontMetrics(UnitsPerEm, Ascender, Descender, 0, 0, 0));
    }

    /// <summary>A truncated directory and a zero-size em are rejected.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task InvalidFontHeaderIsRejected()
    {
        var sfnt = StubFont.BuildSfnt(0, Ascender, Descender, 0, XHeight, CapHeight);
        await Assert.That(FontMetricsReader.Read(sfnt)).IsNull();
        await Assert.That(FontMetricsReader.Read(sfnt.AsSpan(0, HeadRecord))).IsNull();
    }
}
