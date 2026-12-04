// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Search.Sqlite.Tests;

/// <summary>Coverage for <c>SqliteOptionsExtensions</c>.</summary>
public class SqliteOptionsExtensionsTests
{
    /// <summary>Identifies the additional directory excluded by option tests.</summary>
    private const string DraftPrefix = "drafts/";

    /// <summary><c>WithExcludePathPrefixes</c> replaces the list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithExcludePathPrefixesReplaces()
    {
        var o = SqliteOptions.Default.WithExcludePathPrefixes("api/", DraftPrefix);
        await Assert.That(Array.ConvertAll(o.ExcludePathPrefixes, Encoding.UTF8.GetString).AsSpan().SequenceEqual(["api/", DraftPrefix])).IsTrue();
    }

    /// <summary><c>AddExcludePathPrefixes</c> appends.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddExcludePathPrefixesAppends()
    {
        var o = SqliteOptions.Default.WithExcludePathPrefixes("api/").AddExcludePathPrefixes(DraftPrefix);
        await Assert.That(Array.ConvertAll(o.ExcludePathPrefixes, Encoding.UTF8.GetString).AsSpan().SequenceEqual(["api/", DraftPrefix])).IsTrue();
    }

    /// <summary>The single-byte-span exclude overload accepts u8 literals directly.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddExcludePathPrefixesSpanOverload()
    {
        var o = SqliteOptions.Default.AddExcludePathPrefixes("api/"u8);
        await Assert.That(o.ExcludePathPrefixes[0].AsSpan().SequenceEqual("api/"u8)).IsTrue();
    }

    /// <summary><c>ClearExcludePathPrefixes</c> empties the list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ClearExcludePathPrefixesEmpties()
    {
        var o = SqliteOptions.Default.WithExcludePathPrefixes("api/").ClearExcludePathPrefixes();
        await Assert.That(o.ExcludePathPrefixes.Length).IsEqualTo(0);
    }

    /// <summary><c>WithIndexFullBody</c> toggles the flag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithIndexFullBodyToggles()
    {
        await Assert.That(SqliteOptions.Default.WithIndexFullBody(false).IndexFullBody).IsFalse();
        await Assert.That(SqliteOptions.Default.IndexFullBody).IsTrue();
    }

    /// <summary><c>WithMinTokenLength</c> and <c>WithOutputSubdirectory</c> round-trip.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ScalarSettersRoundTrip()
    {
        const int MinTokenLength = 5;
        var o = SqliteOptions.Default.WithMinTokenLength(MinTokenLength).WithOutputSubdirectory("find");
        await Assert.That(o.MinTokenLength).IsEqualTo(MinTokenLength);
        await Assert.That(o.OutputSubdirectory.Value).IsEqualTo("find");
    }

    /// <summary>Frontmatter-key replace + add behave like the other search backends.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FrontmatterKeyReplaceAndAdd()
    {
        var seeded = SqliteOptions.Default.WithSearchableFrontmatterKeys("tags");
        var added = seeded.AddSearchableFrontmatterKeys("summary", "author");
        await Assert.That(Array.ConvertAll(added.SearchableFrontmatterKeys, Encoding.UTF8.GetString)
            .AsSpan().SequenceEqual(["tags", "summary", "author"])).IsTrue();
    }

    /// <summary>Accepts UTF-8 key arrays and a single key, and preserves the options for empty additions.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FrontmatterKeyByteOverloads()
    {
        byte[][] seed = [[.. "tags"u8]];
        byte[][] more = [[.. "description"u8]];
        ApiCompatString[] noText = [];
        byte[][] noBytes = [];
        var options = SqliteOptions.Default.WithSearchableFrontmatterKeys(seed);
        var unchanged = options.AddSearchableFrontmatterKeys(noText).AddSearchableFrontmatterKeys(noBytes);
        var expanded = unchanged.AddSearchableFrontmatterKeys(more).AddSearchableFrontmatterKeys("category"u8);

        await Assert.That(unchanged).IsEqualTo(options);
        await Assert.That(Array.ConvertAll(expanded.SearchableFrontmatterKeys, Encoding.UTF8.GetString)
            .AsSpan().SequenceEqual(["tags", "description", "category"])).IsTrue();
        await Assert.That(expanded.ClearSearchableFrontmatterKeys().SearchableFrontmatterKeys).IsEmpty();
    }

    /// <summary>Accepts UTF-8 prefix arrays and preserves the options for empty additions.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExcludePrefixByteOverloads()
    {
        byte[][] seed = [[.. "api/"u8]];
        byte[][] more = [[.. "drafts/"u8]];
        ApiCompatString[] noText = [];
        byte[][] noBytes = [];
        var options = SqliteOptions.Default.WithExcludePathPrefixes(seed);
        var unchanged = options.AddExcludePathPrefixes(noText).AddExcludePathPrefixes(noBytes);
        var expanded = unchanged.AddExcludePathPrefixes(more);

        await Assert.That(unchanged).IsEqualTo(options);
        await Assert.That(Array.ConvertAll(expanded.ExcludePathPrefixes, Encoding.UTF8.GetString)
            .AsSpan().SequenceEqual(["api/", DraftPrefix])).IsTrue();
    }

    /// <summary><c>WithSectionPriorities(string)</c> encodes UTF-8.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithSectionPrioritiesString()
    {
        var o = SqliteOptions.Default.WithSectionPriorities("guide/:80");
        await Assert.That(Encoding.UTF8.GetString(o.SectionPriorities)).IsEqualTo("guide/:80");
    }

    /// <summary>Both byte-based priority overloads retain the supplied rules.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SectionPriorityByteOverloads()
    {
        var rules = "reference/:79"u8.ToArray();
        var fromArray = SqliteOptions.Default.WithSectionPriorities(rules);
        var fromSpan = SqliteOptions.Default.WithSectionPriorities(rules.AsSpan());

        await Assert.That(ReferenceEquals(fromArray.SectionPriorities, rules)).IsTrue();
        await Assert.That(fromSpan.SectionPriorities.AsSpan().SequenceEqual(rules)).IsTrue();
    }
}
