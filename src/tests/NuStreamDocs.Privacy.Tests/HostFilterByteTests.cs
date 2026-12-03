// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Privacy.Tests;

/// <summary>Direct tests for the byte-only HostFilter overload — the production hot path that decides without UTF-16 transcoding for the scheme + skip-list + allow-list common cases.</summary>
public class HostFilterByteTests
{
    /// <summary>Host used by the userinfo, port and query test cases.</summary>
    private const string ExampleHost = "example.com";

    /// <summary>Non-http(s) schemes are rejected without consulting the allow/skip lists.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RejectsNonHttpScheme()
    {
        HostFilter filter = new(null, null);
        await Assert.That(filter.ShouldLocalize("ftp://example.com/x"u8)).IsFalse();
        await Assert.That(filter.ShouldLocalize("data:image/png;base64,abc"u8)).IsFalse();
        await Assert.That(filter.ShouldLocalize("/relative/path"u8)).IsFalse();
    }

    /// <summary>An empty / no-host URL is rejected.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RejectsHostlessUrl()
    {
        HostFilter filter = new(null, null);
        await Assert.That(filter.ShouldLocalize("https://"u8)).IsFalse();
        await Assert.That(filter.ShouldLocalize(default)).IsFalse();
    }

    /// <summary>Host on the skip list rejects regardless of allow list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SkipListRejects()
    {
        HostFilter filter = new(PrivacyTestHelpers.Utf8("analytics.example"), null);
        await Assert.That(filter.ShouldLocalize("https://analytics.example/track"u8)).IsFalse();
        await Assert.That(filter.ShouldLocalize("https://other.example/x"u8)).IsTrue();
    }

    /// <summary>Skip-list match is case-insensitive.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SkipListIgnoresCase()
    {
        HostFilter filter = new(PrivacyTestHelpers.Utf8("Analytics.Example"), null);
        await Assert.That(filter.ShouldLocalize("https://ANALYTICS.example/x"u8)).IsFalse();
    }

    /// <summary>Allow list restricts when set; non-listed hosts reject.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AllowListRestricts()
    {
        HostFilter filter = new(null, PrivacyTestHelpers.Utf8("only.example"));
        await Assert.That(filter.ShouldLocalize("https://only.example/x"u8)).IsTrue();
        await Assert.That(filter.ShouldLocalize("https://other.example/x"u8)).IsFalse();
    }

    /// <summary>Pattern-only filter forces the string follow-up; an exclude pattern rejects, an include pattern accepts.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PatternFollowupHandlesExclude()
    {
        HostFilter filter = new(
            null,
            null,
            null,
            PrivacyTestHelpers.Utf8("*tracking*"));
        await Assert.That(filter.ShouldLocalize("https://x.example/tracking/pixel"u8)).IsFalse();
        await Assert.That(filter.ShouldLocalize("https://x.example/normal"u8)).IsTrue();
    }

    /// <summary>Userinfo prefix in the URL is stripped before host matching.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StripsUserinfoBeforeHostMatch()
    {
        HostFilter filter = new(PrivacyTestHelpers.Utf8(ExampleHost), null);
        await Assert.That(filter.ShouldLocalize("https://user:pass@example.com/x"u8)).IsFalse();
    }

    /// <summary>Port suffix doesn't break host matching.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IgnoresPortInHostMatch()
    {
        HostFilter filter = new(null, PrivacyTestHelpers.Utf8(ExampleHost));
        await Assert.That(filter.ShouldLocalize("https://example.com:8443/x"u8)).IsTrue();
    }

    /// <summary>An <c>@</c> in the path, as in jsDelivr's npm URLs, is not userinfo, so the host still matches the allow list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AtSignInPathDoesNotChangeHost()
    {
        HostFilter filter = new(null, PrivacyTestHelpers.Utf8("cdn.jsdelivr.net"));
        await Assert.That(filter.ShouldLocalize("https://cdn.jsdelivr.net/npm/glightbox@3.3.1/dist/css/glightbox.min.css"u8)).IsTrue();
        await Assert.That(filter.ShouldLocalize("https://other.example/npm/x@1.0.0/cdn.jsdelivr.net"u8)).IsFalse();
    }

    /// <summary>An <c>@</c> in the query or fragment is not userinfo either.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AtSignInQueryOrFragmentDoesNotChangeHost()
    {
        HostFilter filter = new(PrivacyTestHelpers.Utf8(ExampleHost), null);
        await Assert.That(filter.ShouldLocalize("https://example.com?to=user@other.example"u8)).IsFalse();
        await Assert.That(filter.ShouldLocalize("https://example.com#user@other.example"u8)).IsFalse();
    }
}
