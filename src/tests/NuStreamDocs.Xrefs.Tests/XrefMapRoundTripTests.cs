// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.Xrefs.Tests;

/// <summary>Round-trip tests for <c>XrefMapWriter</c> + <c>XrefMapReader</c>.</summary>
public class XrefMapRoundTripTests
{
    /// <summary>Names the catalog written by round-trip tests.</summary>
    private const string MapFileName = "xrefmap.json";

    /// <summary>Writing then reading the same payload reproduces the entries.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RoundTripsEveryEntry()
    {
        using var temp = TempDir.Create();
        var map = Path.Combine(temp.Root, MapFileName);
        (byte[] Id, byte[] Url)[] entries = [([.. "Foo.Bar"u8], [.. "api/Foo.Bar.html"u8]), ([.. "Baz"u8], [.. "api/Baz.html"u8])];
        XrefMapWriter.Write(
            map,
            [.. "https://example.com/"u8],
            entries);

        var bytes = await File.ReadAllBytesAsync(map);
        var payload = XrefMapReader.Read(bytes);

        await Assert.That(payload.BaseUrl.AsSpan().SequenceEqual("https://example.com/"u8)).IsTrue();
        await Assert.That(payload.Entries.Length).IsEqualTo(entries.Length);
    }

    /// <summary>Empty <c>baseUrl</c> is omitted from the emitted document.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyBaseUrlIsOmitted()
    {
        using var temp = TempDir.Create();
        var map = Path.Combine(temp.Root, MapFileName);
        XrefMapWriter.Write(map, [], [([.. "Foo"u8], [.. "f.html"u8])]);

        var text = await File.ReadAllTextAsync(map, Encoding.UTF8);
        await Assert.That(text.Contains("baseUrl", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>A shorter export after a large export contains only the new references.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ConsecutiveExportsDoNotRetainWrittenBytes()
    {
        const int LongHrefSize = 4096;
        using var temp = TempDir.Create();
        var map = Path.Combine(temp.Root, MapFileName);
        var longHref = Encoding.UTF8.GetBytes(new string('x', LongHrefSize));
        XrefMapWriter.Write(map, [.. "https://other.test/"u8], [([.. "Old"u8], longHref)]);
        XrefMapWriter.Write(map, [], [([.. "New"u8], [.. "new.html"u8])]);

        var bytes = await File.ReadAllBytesAsync(map, CancellationToken.None);
        await Assert.That(bytes.AsSpan().SequenceEqual("{\"references\":[{\"uid\":\"New\",\"href\":\"new.html\"}]}"u8)).IsTrue();
    }

    /// <summary>Entries are emitted in ordinal-sorted UID order so diffs are stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EntriesAreSortedByUid()
    {
        using var temp = TempDir.Create();
        var map = Path.Combine(temp.Root, MapFileName);
        XrefMapWriter.Write(
            map,
            [],
            [([.. "Zebra"u8], [.. "z.html"u8]), ([.. "Apple"u8], [.. "a.html"u8]), ([.. "Mango"u8], [.. "m.html"u8])]);

        var bytes = await File.ReadAllBytesAsync(map);
        var payload = XrefMapReader.Read(bytes);

        await Assert.That(payload.Entries[0].Uid.AsSpan().SequenceEqual("Apple"u8)).IsTrue();
        await Assert.That(payload.Entries[1].Uid.AsSpan().SequenceEqual("Mango"u8)).IsTrue();
        await Assert.That(payload.Entries[2].Uid.AsSpan().SequenceEqual("Zebra"u8)).IsTrue();
    }

    /// <summary>Reader tolerates an empty document.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReaderHandlesEmptyDocument()
    {
        var payload = XrefMapReader.Read("{}"u8);
        await Assert.That(payload.Entries.Length).IsEqualTo(0);
        await Assert.That(payload.BaseUrl.Length).IsEqualTo(0);
    }

    /// <summary>Reader skips entries missing either <c>uid</c> or <c>href</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReaderSkipsMalformedEntries()
    {
        var payload =
            XrefMapReader.Read(
                "{\"references\":[{\"uid\":\"x\"},{\"href\":\"y.html\"},{\"uid\":\"z\",\"href\":\"z.html\"}]}"u8);
        await Assert.That(payload.Entries.Length).IsEqualTo(1);
        await Assert.That(payload.Entries[0].Uid.AsSpan().SequenceEqual("z"u8)).IsTrue();
    }

    /// <summary>Reader tolerates and skips unknown DocFX fields (<c>name</c>, <c>fullName</c>, <c>commentId</c>).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReaderTolerantOfDocFxExtraFields()
    {
        var payload =
            XrefMapReader.Read(
                "{\"references\":[{\"uid\":\"x\",\"name\":\"X\",\"fullName\":\"Foo.X\",\"href\":\"x.html\"}]}"u8);
        await Assert.That(payload.Entries.Length).IsEqualTo(1);
        await Assert.That(payload.Entries[0].Uid.AsSpan().SequenceEqual("x"u8)).IsTrue();
        await Assert.That(payload.Entries[0].Href.AsSpan().SequenceEqual("x.html"u8)).IsTrue();
    }
}
