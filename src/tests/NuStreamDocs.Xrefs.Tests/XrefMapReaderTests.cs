// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;

namespace NuStreamDocs.Xrefs.Tests;

/// <summary>Direct tests for XrefMapReader covering its tolerance branches.</summary>
public class XrefMapReaderTests
{
    /// <summary>Non-object root returns an empty payload.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NonObjectRoot()
    {
        var payload = XrefMapReader.Read("[]"u8);
        await Assert.That(payload.Entries.Length).IsEqualTo(0);
    }

    /// <summary>Document with only baseUrl is captured.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BaseUrlOnly()
    {
        var json = """{"baseUrl": "https://docs.test/"}"""u8;
        var payload = XrefMapReader.Read(json);
        await Assert.That(payload.BaseUrl.AsSpan().SequenceEqual("https://docs.test/"u8)).IsTrue();
    }

    /// <summary>Unknown top-level keys are skipped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnknownTopLevelKeysSkipped()
    {
        var json = """{"version":1,"baseUrl":"/x/","extra":{"deep":[1,2]},"references":[{"uid":"A","href":"/a"}]}"""u8;
        var payload = XrefMapReader.Read(json);
        await Assert.That(payload.BaseUrl.AsSpan().SequenceEqual("/x/"u8)).IsTrue();
        await Assert.That(payload.Entries.Length).IsEqualTo(1);
    }

    /// <summary>Entries missing uid or href are dropped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IncompleteEntriesDropped()
    {
        var json = """
                   {"references":[
                       {"uid":"A","href":"/a"},
                       {"uid":"B"},
                       {"href":"/c"},
                       {"name":"unrelated"}
                   ]}
                   """u8;
        var payload = XrefMapReader.Read(json);
        await Assert.That(payload.Entries.Length).IsEqualTo(1);
        await Assert.That(payload.Entries[0].Uid.AsSpan().SequenceEqual("A"u8)).IsTrue();
    }

    /// <summary>Non-object items inside the references array are skipped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NonObjectArrayItemSkipped()
    {
        var json = """{"references":[1,"x",null,{"uid":"A","href":"/a"}]}"""u8;
        var payload = XrefMapReader.Read(json);
        await Assert.That(payload.Entries.Length).IsEqualTo(1);
    }

    /// <summary>References field that isn't an array is ignored.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReferencesNotArray()
    {
        var payload = XrefMapReader.Read("""{"references":"not an array"}"""u8);
        await Assert.That(payload.Entries.Length).IsEqualTo(0);
    }

    /// <summary>Unknown reference fields (name, commentId, fullName) are tolerated.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnknownReferenceFieldsTolerated()
    {
        var json = """
                   {"references":[
                       {"uid":"X","name":"X.Display","fullName":"Some.Namespace.X","commentId":"T:Some.Namespace.X","href":"/x.html"}
                   ]}
                   """u8.ToArray();
        var payload = XrefMapReader.Read(json);
        await Assert.That(payload.Entries.Length).IsEqualTo(1);
        await Assert.That(payload.Entries[0].Uid.AsSpan().SequenceEqual("X"u8)).IsTrue();
        await Assert.That(payload.Entries[0].Href.AsSpan().SequenceEqual("/x.html"u8)).IsTrue();
    }

    /// <summary>Ignores values with the wrong shape and decodes escaped UTF-8 strings in valid entries.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Read_NonstringAndEscapedFields_ReturnsOnlyValidEntries()
    {
        var json = """
            {
                "baseUrl": [13],
                "references": [
                    {"uid": [1], "href": "ignored"},
                    {"uid": "", "href": "ignored"},
                    {"uid": "A\u003aB", "href": "parts\/file"}
                ]
            }
            """u8;
        var payload = XrefMapReader.Read(json);

        await Assert.That(payload.BaseUrl).IsEmpty();
        await Assert.That(payload.Entries).HasSingleItem();
        await Assert.That(payload.Entries[0].Uid.AsSpan().SequenceEqual("A:B"u8)).IsTrue();
        await Assert.That(payload.Entries[0].Href.AsSpan().SequenceEqual("parts/file"u8)).IsTrue();
    }

    /// <summary>Large decoded IDs preserve Unicode scalars rather than JSON escape bytes.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task Read_LongEscapedUid_PreservesDecodedUtf8()
    {
        const int ScalarCount = 80;
        const string EncodedScalar = "\\u03b2";
        var encodedId = new StringBuilder(ScalarCount * EncodedScalar.Length);
        for (var i = 0; i < ScalarCount; i++)
        {
            _ = encodedId.Append(EncodedScalar);
        }

        var input = Encoding.UTF8.GetBytes($$"""{"references":[{"uid":"{{encodedId}}","href":"relative.html"}]}""");
        var entries = XrefMapReader.Read(input).Entries;
        await Assert.That(entries).HasSingleItem();
        var (id, href) = entries[0];

        await Assert.That(Encoding.UTF8.GetString(id)).IsEqualTo(new('β', ScalarCount));
        await Assert.That(href.AsSpan().SequenceEqual("relative.html"u8)).IsTrue();
    }

    /// <summary>Invalid UTF-8 bytes cannot become a registered reference ID.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task Read_InvalidUtf8Uid_ThrowsInvalidOperationException()
    {
        const byte InvalidUtf8 = 0xff;
        byte[] input = [.. "{\"references\":[{\"uid\":\""u8, InvalidUtf8, .. "\",\"href\":\"relative.html\"}]}"u8];
        await Assert.That(() => XrefMapReader.Read(input)).Throws<InvalidOperationException>();
    }

    /// <summary>Incomplete JSON is rejected inside any level of the document.</summary>
    /// <param name="json">Truncated JSON input.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("{\"baseUrl\":\"https://example.test\"")]
    [Arguments("{\"references\": [")]
    [Arguments("{\"references\": [{\"uid\":\"Widget\"")]
    public async Task Read_TruncatedContainer_ThrowsJsonException(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        await Assert.That(() => XrefMapReader.Read(bytes)).Throws<JsonException>();
    }
}
