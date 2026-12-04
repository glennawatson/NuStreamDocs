// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Search.Lunr.Tests;

/// <summary>Behavior tests for <c>LunrOptionsExtensions</c>.</summary>
public class LunrOptionsExtensionsTests
{
    /// <summary>The scalar builders preserve the directory, document length, and compression choices.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ScalarOptions_PreserveConfiguredValues()
    {
        const int MinimumDocumentLength = 16;
        var options = LunrOptions.Default
            .WithOutputSubdirectory("indexes")
            .WithMinTokenLength(MinimumDocumentLength)
            .WithCompression(SearchCompression.Smallest);
        await Assert.That(options.OutputSubdirectory.Value).IsEqualTo("indexes");
        await Assert.That(options.MinTokenLength).IsEqualTo(MinimumDocumentLength);
        await Assert.That(options.Compression).IsEqualTo(SearchCompression.Smallest);
    }

    /// <summary><c>WithLanguage</c> encodes the supplied string into UTF-8 bytes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithLanguageString()
    {
        var fr = LunrOptions.Default.WithLanguage("fr");
        await Assert.That(fr.Language.AsSpan().SequenceEqual("fr"u8)).IsTrue();
    }

    /// <summary>Span overload accepts a UTF-8 literal directly.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithLanguageSpan()
    {
        var de = LunrOptions.Default.WithLanguage("de"u8);
        await Assert.That(de.Language.AsSpan().SequenceEqual("de"u8)).IsTrue();
    }

    /// <summary>Byte-array overload stores the supplied array verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithLanguageBytesStoresVerbatim()
    {
        byte[] lang = [.. "es"u8];
        var es = LunrOptions.Default.WithLanguage(lang);
        await Assert.That(es.Language).IsSameReferenceAs(lang);
    }

    /// <summary><c>WithExtraStopwords</c> replaces the existing list, encoding to UTF-8.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithExtraStopwordsString()
    {
        var updated = LunrOptions.Default.WithExtraStopwords("foo", "bar");
        await Assert.That(Array.ConvertAll(updated.ExtraStopwords, Encoding.UTF8.GetString).AsSpan().SequenceEqual(["foo", "bar"])).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(updated.ExtraStopwords[0])).IsEqualTo("foo");
    }

    /// <summary><c>AddExtraStopwords</c> appends.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddExtraStopwordsAppends()
    {
        var seeded = LunrOptions.Default.WithExtraStopwords("foo");
        var afterString = seeded.AddExtraStopwords("bar");
        var afterBytes = afterString.AddExtraStopwords([[.. "baz"u8]]);
        await Assert.That(Array.ConvertAll(afterBytes.ExtraStopwords, Encoding.UTF8.GetString).AsSpan().SequenceEqual(["foo", "bar", "baz"])).IsTrue();
    }

    /// <summary><c>ClearExtraStopwords</c> empties the list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ClearExtraStopwordsEmpties()
    {
        var cleared = LunrOptions.Default
            .WithExtraStopwords("foo")
            .ClearExtraStopwords();
        await Assert.That(cleared.ExtraStopwords.Length).IsEqualTo(0);
    }

    /// <summary>The single-byte-span stopword overload accepts u8 literals directly.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SpanOverloadAcceptsU8Literal()
    {
        var updated = LunrOptions.Default.AddExtraStopwords("foo"u8);
        await Assert.That(updated.ExtraStopwords[0].AsSpan().SequenceEqual("foo"u8)).IsTrue();
    }

    /// <summary>Frontmatter-key replace + add work the same as Pagefind's variant.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FrontmatterKeyReplaceAndAdd()
    {
        var seeded = LunrOptions.Default.WithSearchableFrontmatterKeys("tags");
        var added = seeded.AddSearchableFrontmatterKeys("summary", "author");
        await Assert.That(Array.ConvertAll(added.SearchableFrontmatterKeys, Encoding.UTF8.GetString).AsSpan().SequenceEqual(["tags", "summary", "author"])).IsTrue();
    }

    /// <summary>UTF-8 frontmatter keys keep their original bytes and append in order.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SearchableFrontmatterKeys_AppendBytesAndSpan_KeepOrder()
    {
        byte[][] keys = [[.. "tags"u8]];
        var seeded = LunrOptions.Default.WithSearchableFrontmatterKeys(keys);
        var added = seeded.AddSearchableFrontmatterKeys([[.. "description"u8]]).AddSearchableFrontmatterKeys("category"u8);

        await Assert.That(seeded.SearchableFrontmatterKeys).IsSameReferenceAs(keys);
        var decoded = Array.ConvertAll(added.SearchableFrontmatterKeys, Encoding.UTF8.GetString);
        await Assert.That(decoded.AsSpan().SequenceEqual(["tags", "description", "category"])).IsTrue();
        await Assert.That(added.ClearSearchableFrontmatterKeys().SearchableFrontmatterKeys.Length).IsEqualTo(0);
    }

    /// <summary>Appending no frontmatter keys leaves the configured array intact for both input types.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AddSearchableFrontmatterKeys_EmptyInputs_KeepExistingKeys()
    {
        var seeded = LunrOptions.Default.WithSearchableFrontmatterKeys("tags");
        ApiCompatString[] noText = [];
        byte[][] noBytes = [];
        await Assert.That(seeded.AddSearchableFrontmatterKeys(noText).SearchableFrontmatterKeys).IsSameReferenceAs(seeded.SearchableFrontmatterKeys);
        await Assert.That(seeded.AddSearchableFrontmatterKeys(noBytes).SearchableFrontmatterKeys).IsSameReferenceAs(seeded.SearchableFrontmatterKeys);
    }

    /// <summary>Appending no stopwords leaves the configured UTF-8 array intact.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AddExtraStopwords_EmptyInputs_KeepExistingWords()
    {
        byte[][] words = [[.. "example"u8]];
        var seeded = LunrOptions.Default.WithExtraStopwords(words);
        ApiCompatString[] noText = [];
        byte[][] noBytes = [];

        await Assert.That(seeded.ExtraStopwords).IsSameReferenceAs(words);
        await Assert.That(seeded.AddExtraStopwords(noText).ExtraStopwords).IsSameReferenceAs(words);
        await Assert.That(seeded.AddExtraStopwords(noBytes).ExtraStopwords).IsSameReferenceAs(words);
    }

    /// <summary><c>WithSectionPriorities(string)</c> encodes UTF-8.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithSectionPrioritiesString()
    {
        var updated = LunrOptions.Default.WithSectionPriorities("guide/:80");
        await Assert.That(Encoding.UTF8.GetString(updated.SectionPriorities)).IsEqualTo("guide/:80");
    }

    /// <summary>The byte overload reuses the supplied bytes; the span overload preserves their content.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WithSectionPriorities_Utf8Input_PreservesPriorityText()
    {
        byte[] priorities = [.. "api/:50"u8];
        var fromArray = LunrOptions.Default.WithSectionPriorities(priorities);
        var fromSpan = LunrOptions.Default.WithSectionPriorities("api/:50"u8);

        await Assert.That(fromArray.SectionPriorities).IsSameReferenceAs(priorities);
        await Assert.That(fromSpan.SectionPriorities.AsSpan().SequenceEqual(priorities)).IsTrue();
    }
}
