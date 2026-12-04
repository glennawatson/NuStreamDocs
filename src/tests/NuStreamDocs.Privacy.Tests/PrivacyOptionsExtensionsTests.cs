// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Privacy.Tests;

/// <summary>Behavior tests for <c>PrivacyOptionsExtensions</c>'s host-list helpers.</summary>
public class PrivacyOptionsExtensionsTests
{
    /// <summary>Custom Host used by the test cases.</summary>
    private const string CustomHost = "custom.example";

    /// <summary>First Host used by the test cases.</summary>
    private const string FirstHost = "a.example";

    /// <summary>Second Host used by the test cases.</summary>
    private const string SecondHost = "b.example";

    /// <summary>Cdn Pattern used by the test cases.</summary>
    private const string CdnPattern = "https://*.cdn/**";

    /// <summary>Alternate URL pattern for append operations.</summary>
    private const string OtherPattern = "https://other.test/*";

    /// <summary>Final URL pattern for ordered append operations.</summary>
    private const string LastPattern = "https://last.test/*";

    /// <summary>Audit File Name used by the test cases.</summary>
    private const string AuditFileName = "audit.json";

    /// <summary>Cache Directory used by the test cases.</summary>
    private const string CacheDirectory = "/var/cache/p";

    /// <summary>Csp File Name used by the test cases.</summary>
    private const string CspFileName = "csp.json";

    /// <summary>Added Host Count used by the test cases.</summary>
    private const int AddedHostCount = 2;

    /// <summary>Gets the custom host as UTF-8 bytes.</summary>
    private static ReadOnlySpan<byte> CustomHostBytes => "custom.example"u8;

    /// <summary>Gets the tracker pattern used by the test cases.</summary>
    private static ReadOnlySpan<byte> TrackerPattern => "https://*.tracker/**"u8;

    /// <summary>Verifies path overloads agree on Unicode and that a supplied span remains caller-owned.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WithAssetDirectory_PathOrSpan_UsesEquivalentOwnedBytes()
    {
        DirectoryPath path = "assets/café";
        byte[] bytes = [.. "assets/café"u8];
        var byPath = PrivacyOptions.Default.WithAssetDirectory(path);
        var bySpan = PrivacyOptions.Default.WithAssetDirectory(bytes.AsSpan());
        bytes[0] = (byte)'X';

        await Assert.That(bySpan.AssetDirectory.AsSpan().SequenceEqual(byPath.AssetDirectory)).IsTrue();
        await Assert.That(static () => PrivacyOptions.Default.WithAssetDirectory(default(DirectoryPath))).Throws<ArgumentException>();
    }

    /// <summary>Verifies appending empty input leaves host filters unchanged and new bytes are appended in order.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HostOptions_AppendAndReplace_PreservesOrderAndEmptyInput()
    {
        var initial = PrivacyOptions.Default.WithHostsAllowed(PrivacyTestHelpers.Utf8(FirstHost));
        var unchanged = initial.AddHostsAllowed((string[])[]).AddHostsAllowed((byte[][])[]).AddHostsToSkip((byte[][])[]);
        var extended = unchanged.AddHostsAllowed(PrivacyTestHelpers.Utf8(SecondHost));

        await Assert.That(unchanged.HostsAllowed).IsSameReferenceAs(initial.HostsAllowed);
        await Assert.That(unchanged.HostsToSkip).IsSameReferenceAs(initial.HostsToSkip);
        await Assert.That(Decode(extended.HostsAllowed).AsSpan().SequenceEqual([FirstHost, SecondHost])).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(extended.HostsAllowed[1])).IsEqualTo(SecondHost);
    }

    /// <summary>Verifies that UTF-16 and UTF-8 pattern options can be mixed without changing order.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task UrlPatterns_AppendAndReplace_PreservesOrderAndEmptyInput()
    {
        var first = PrivacyOptions.Default.WithUrlIncludePatterns(PrivacyTestHelpers.Utf8(CdnPattern)).WithUrlExcludePatterns(CdnPattern);
        var unchanged = first
            .AddUrlIncludePatterns((string[])[])
            .AddUrlIncludePatterns((byte[][])[])
            .AddUrlExcludePatterns((string[])[])
            .AddUrlExcludePatterns((byte[][])[]);
        var more = unchanged
            .AddUrlIncludePatterns(PrivacyTestHelpers.Utf8(OtherPattern))
            .AddUrlExcludePatterns(OtherPattern)
            .AddUrlExcludePatterns(PrivacyTestHelpers.Utf8(LastPattern));

        await Assert.That(unchanged.UrlIncludePatterns).IsSameReferenceAs(first.UrlIncludePatterns);
        await Assert.That(unchanged.UrlExcludePatterns).IsSameReferenceAs(first.UrlExcludePatterns);
        await Assert.That(Decode(more.UrlIncludePatterns).AsSpan().SequenceEqual([CdnPattern, OtherPattern])).IsTrue();
        await Assert.That(Decode(more.UrlExcludePatterns).AsSpan().SequenceEqual([CdnPattern, OtherPattern, LastPattern])).IsTrue();
    }

    /// <summary><see cref="PrivacyOptions.Default"/> ships with the well-known never-localize hosts populated, so consumers don't have to repeat the boilerplate.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultOptionsCarryWellKnownSkipHosts()
    {
        var hosts = Decode(PrivacyOptions.Default.HostsToSkip);
        await Assert.That(hosts).Contains("github.com");
        await Assert.That(hosts).Contains("raw.githubusercontent.com");
        await Assert.That(hosts).Contains("twitter.com");
        await Assert.That(hosts).Contains("x.com");
        await Assert.That(hosts).Contains("youtube.com");
    }

    /// <summary><c>WithHostsToSkip(string[])</c> replaces the entire skip list, dropping the well-known defaults.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithHostsToSkipReplacesTheList()
    {
        var updated = PrivacyOptions.Default.WithHostsToSkip(CustomHost);
        var hosts = Decode(updated.HostsToSkip);
        await Assert.That(hosts.Length).IsEqualTo(1);
        await Assert.That(hosts[0]).IsEqualTo(CustomHost);
    }

    /// <summary><c>AddHostsToSkip(string[])</c> appends to the existing list, preserving the well-known defaults.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddHostsToSkipAppendsToExistingList()
    {
        var defaultCount = PrivacyOptions.Default.HostsToSkip.Length;
        var updated = PrivacyOptions.Default.AddHostsToSkip("reactivex.slack.com", "discord.gg");

        await Assert.That(updated.HostsToSkip.Length).IsEqualTo(defaultCount + AddedHostCount);
        var hosts = Decode(updated.HostsToSkip);
        await Assert.That(hosts).Contains("github.com");
        await Assert.That(hosts).Contains("reactivex.slack.com");
        await Assert.That(hosts).Contains("discord.gg");
    }

    /// <summary><c>AddHostsToSkip(string[])</c> with an empty array returns the source unchanged.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddHostsToSkipWithEmptyInputIsNoOp()
    {
        var updated = PrivacyOptions.Default.AddHostsToSkip((string[])[]);
        var defaults = PrivacyOptions.Default.HostsToSkip;
        await Assert.That(updated.HostsToSkip.Length).IsEqualTo(defaults.Length);
        for (var i = 0; i < defaults.Length; i++)
        {
            await Assert.That(updated.HostsToSkip[i].AsSpan().SequenceEqual(defaults[i])).IsTrue();
        }
    }

    /// <summary><c>ClearHostsToSkip</c> empties the list — drops both defaults and any caller-added entries.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ClearHostsToSkipEmptiesTheList()
    {
        var updated = PrivacyOptions.Default
            .AddHostsToSkip(CustomHost)
            .ClearHostsToSkip();
        await Assert.That(updated.HostsToSkip.Length).IsEqualTo(0);
    }

    /// <summary>The UTF-8 byte overload of <c>WithHostsToSkip</c> stores the raw bytes verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithHostsToSkipByteOverloadStoresBytesVerbatim()
    {
        byte[][] hosts = [[.. CustomHostBytes], [.. "another.example"u8]];
        var updated = PrivacyOptions.Default.WithHostsToSkip(hosts);
        await Assert.That(updated.HostsToSkip.Length).IsEqualTo(hosts.Length);
        for (var i = 0; i < hosts.Length; i++)
        {
            await Assert.That(updated.HostsToSkip[i].AsSpan().SequenceEqual(hosts[i])).IsTrue();
        }
    }

    /// <summary>The UTF-8 byte overload of <c>AddHostsToSkip</c> appends raw bytes to the existing list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddHostsToSkipByteOverloadAppends()
    {
        var defaultCount = PrivacyOptions.Default.HostsToSkip.Length;
        byte[][] hosts = [[.. CustomHostBytes]];
        var updated = PrivacyOptions.Default.AddHostsToSkip(hosts);
        await Assert.That(updated.HostsToSkip.Length).IsEqualTo(defaultCount + 1);
        var decoded = Decode(updated.HostsToSkip);
        await Assert.That(decoded).Contains(CustomHost);
    }

    /// <summary><c>WithHostsAllowed(string[])</c> replaces the allow list (which is empty by default).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithHostsAllowedReplacesAllowList()
    {
        var updated = PrivacyOptions.Default.WithHostsAllowed(FirstHost, SecondHost);
        var hosts = Decode(updated.HostsAllowed);
        await Assert.That(hosts.Length).IsEqualTo(AddedHostCount);
        await Assert.That(hosts[0]).IsEqualTo(FirstHost);
        await Assert.That(hosts[1]).IsEqualTo(SecondHost);
    }

    /// <summary><c>AddHostsAllowed</c> + <c>ClearHostsAllowed</c> mirror the skip-list semantics.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddAndClearHostsAllowed()
    {
        var added = PrivacyOptions.Default.AddHostsAllowed(FirstHost, SecondHost);
        await Assert.That(added.HostsAllowed.Length).IsEqualTo(AddedHostCount);

        var cleared = added.ClearHostsAllowed();
        await Assert.That(cleared.HostsAllowed.Length).IsEqualTo(0);
    }

    /// <summary><c>WithUrlIncludePatterns</c> / <c>WithUrlExcludePatterns</c> support both string and byte forms.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UrlPatternHelpersStringAndByteForms()
    {
        var stringForm = PrivacyOptions.Default.WithUrlIncludePatterns("https://*.example/**");
        await Assert.That(stringForm.UrlIncludePatterns.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(stringForm.UrlIncludePatterns[0])).IsEqualTo("https://*.example/**");

        byte[][] excludes = [[.. TrackerPattern]];
        var byteForm = PrivacyOptions.Default.WithUrlExcludePatterns(excludes);
        await Assert.That(byteForm.UrlExcludePatterns).IsSameReferenceAs(excludes);

        var added = byteForm.AddUrlIncludePatterns(CdnPattern);
        await Assert.That(added.UrlIncludePatterns.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(added.UrlIncludePatterns[0])).IsEqualTo(CdnPattern);

        var cleared = added.ClearUrlIncludePatterns().ClearUrlExcludePatterns();
        await Assert.That(cleared.UrlIncludePatterns.Length).IsEqualTo(0);
        await Assert.That(cleared.UrlExcludePatterns.Length).IsEqualTo(0);
    }

    /// <summary>Single-path scalar helpers (<c>WithAuditManifestPath</c>, <c>WithCacheDirectory</c>, <c>WithCspManifestPath</c>) accept both strings and UTF-8 bytes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PathHelpersStringAndByteForms()
    {
        // String form encodes via Utf8Encoder.Encode (empty maps to empty).
        var byString = PrivacyOptions.Default
            .WithAuditManifestPath(AuditFileName)
            .WithCacheDirectory(CacheDirectory)
            .WithCspManifestPath(CspFileName);
        await Assert.That(Encoding.UTF8.GetString(byString.AuditManifestPath)).IsEqualTo(AuditFileName);
        await Assert.That(Encoding.UTF8.GetString(byString.CacheDirectory)).IsEqualTo(CacheDirectory);
        await Assert.That(Encoding.UTF8.GetString(byString.CspManifestPath)).IsEqualTo(CspFileName);

        // Byte form stores verbatim.
        byte[] auditBytes = [.. "a.json"u8];
        byte[] cacheBytes = [.. "/c"u8];
        byte[] cspBytes = [.. "c.json"u8];
        var byBytes = PrivacyOptions.Default
            .WithAuditManifestPath(auditBytes)
            .WithCacheDirectory(cacheBytes)
            .WithCspManifestPath(cspBytes);
        await Assert.That(byBytes.AuditManifestPath).IsSameReferenceAs(auditBytes);
        await Assert.That(byBytes.CacheDirectory).IsSameReferenceAs(cacheBytes);
        await Assert.That(byBytes.CspManifestPath).IsSameReferenceAs(cspBytes);
    }

    /// <summary>Single-entry <see cref="ReadOnlySpan{T}"/> overloads for the host / URL-pattern adders accept <c>"..."u8</c> literals directly.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SpanOverloadsAcceptU8LiteralsDirectly()
    {
        var defaultCount = PrivacyOptions.Default.HostsToSkip.Length;
        var updated = PrivacyOptions.Default
            .AddHostsToSkip(CustomHostBytes)
            .AddHostsAllowed("allowed.example"u8)
            .AddUrlIncludePatterns("https://*.cdn/**"u8)
            .AddUrlExcludePatterns(TrackerPattern);

        await Assert.That(updated.HostsToSkip.Length).IsEqualTo(defaultCount + 1);
        await Assert.That(updated.HostsToSkip[^1].AsSpan().SequenceEqual(CustomHostBytes)).IsTrue();
        await Assert.That(updated.HostsAllowed[^1].AsSpan().SequenceEqual("allowed.example"u8)).IsTrue();
        await Assert.That(updated.UrlIncludePatterns[^1].AsSpan().SequenceEqual("https://*.cdn/**"u8)).IsTrue();
        await Assert.That(updated.UrlExcludePatterns[^1].AsSpan().SequenceEqual(TrackerPattern)).IsTrue();
    }

    /// <summary><see cref="ReadOnlySpan{T}"/> overloads on the path scalars accept <c>"..."u8</c> literals directly.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PathScalarSpanOverloadsAcceptU8LiteralsDirectly()
    {
        var updated = PrivacyOptions.Default
            .WithAuditManifestPath("audit.json"u8)
            .WithCacheDirectory("/var/cache/p"u8)
            .WithCspManifestPath("csp.json"u8);
        await Assert.That(updated.AuditManifestPath.AsSpan().SequenceEqual("audit.json"u8)).IsTrue();
        await Assert.That(updated.CacheDirectory.AsSpan().SequenceEqual("/var/cache/p"u8)).IsTrue();
        await Assert.That(updated.CspManifestPath.AsSpan().SequenceEqual("csp.json"u8)).IsTrue();
    }

    /// <summary>Helper to decode <see cref="PrivacyOptions.HostsToSkip"/> / <see cref="PrivacyOptions.HostsAllowed"/> for assertion.</summary>
    /// <param name="hosts">UTF-8 host arrays.</param>
    /// <returns>Decoded host strings.</returns>
    private static string[] Decode(byte[][] hosts)
    {
        var result = new string[hosts.Length];
        for (var i = 0; i < hosts.Length; i++)
        {
            result[i] = Encoding.UTF8.GetString(hosts[i]);
        }

        return result;
    }
}
