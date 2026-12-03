// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Privacy;

/// <summary>Configuration for <see cref="PrivacyPlugin"/>; string-shaped construction helpers live on <see cref="PrivacyOptionsExtensions"/>.</summary>
/// <param name="Enabled">Master switch. When false, the plugin is a no-op.</param>
/// <param name="AssetDirectory">UTF-8 forward-slash relative directory the externalized assets are written to (default <c>assets/external</c>).</param>
/// <param name="DownloadParallelism">Maximum number of concurrent HTTP downloads.</param>
/// <param name="DownloadTimeout">Per-request HTTP timeout.</param>
/// <param name="HostsToSkip">UTF-8 hosts that should be left as external links. Empty by default.</param>
/// <param name="HostsAllowed">When non-empty, only URLs whose host matches this UTF-8 list are localized.</param>
/// <param name="AuditOnly">When true, the plugin scans pages and records the external-URL set without rewriting HTML or downloading anything.</param>
/// <param name="AuditManifestPath">UTF-8 forward-slash relative path under the output root where the audit manifest is written. Empty disables emission.</param>
/// <param name="AddRelNoOpener">When true, every external <c>&lt;a href&gt;</c> gains <c>rel="noopener noreferrer"</c>.</param>
/// <param name="AddTargetBlank">When true, every external <c>&lt;a href&gt;</c> gains <c>target="_blank"</c>.</param>
/// <param name="UpgradeMixedContent">When true, <c>http://</c> URLs are rewritten to <c>https://</c> before further processing.</param>
/// <param name="FailOnError">When true, any failed asset download raises an exception during finalize.</param>
/// <param name="CacheDirectory">UTF-8 absolute path to the on-disk cache that survives <c>clean</c> builds. Empty falls back to <c>{outputRoot}/.cache/privacy</c>.</param>
/// <param name="MaxRetries">Maximum retry attempts per asset on transient HTTP failures.</param>
/// <param name="UrlIncludePatterns">UTF-8 URL-level glob patterns that broaden the allow set beyond <see cref="HostsAllowed"/>.</param>
/// <param name="UrlExcludePatterns">UTF-8 URL-level glob patterns that drop matched URLs even when the host would otherwise pass.</param>
/// <param name="GenerateCspManifest">When true, the plugin computes SHA-256 hashes of every inline <c>&lt;style&gt;</c>/<c>&lt;script&gt;</c> body.</param>
/// <param name="CspManifestPath">UTF-8 forward-slash relative path under the output root where the CSP-hash manifest is written.</param>
[System.Diagnostics.DebuggerDisplay("PrivacyOptions: {ToString(),nq}")]
public readonly record struct PrivacyOptions(
    bool Enabled,
    byte[] AssetDirectory,
    int DownloadParallelism,
    TimeSpan DownloadTimeout,
    byte[][] HostsToSkip,
    byte[][] HostsAllowed,
    bool AuditOnly,
    byte[] AuditManifestPath,
    bool AddRelNoOpener,
    bool AddTargetBlank,
    bool UpgradeMixedContent,
    bool FailOnError,
    byte[] CacheDirectory,
    int MaxRetries,
    byte[][] UrlIncludePatterns,
    byte[][] UrlExcludePatterns,
    bool GenerateCspManifest,
    byte[] CspManifestPath)
{
    /// <summary>Default <see cref="DownloadParallelism"/> — concurrent HTTP downloads when the caller doesn't override it.</summary>
    private const int DefaultDownloadParallelism = 4;

    /// <summary>Default <see cref="MaxRetries"/> — retry attempts per asset on transient HTTP failures.</summary>
    private const int DefaultMaxRetries = 3;

    /// <summary>Default <see cref="DownloadTimeout"/> in seconds.</summary>
    private const int DefaultDownloadTimeoutSeconds = 10;

    /// <summary>
    /// Default <see cref="HostsToSkip"/> entries — well-known hosts that should remain external (source-control providers,
    /// social networks, video embeds, and analytics services, which ask sites to load their current script from them).
    /// </summary>
    private static readonly byte[][] WellKnownHostsToSkip =
    [
        [.. "static.cloudflareinsights.com"u8],
        [.. "www.googletagmanager.com"u8],
        [.. "plausible.io"u8],
        [.. "cloud.umami.is"u8],
        [.. "cdn.usefathom.com"u8],
        [.. "github.com"u8],
        [.. "raw.githubusercontent.com"u8],
        [.. "gist.github.com"u8],
        [.. "gitlab.com"u8],
        [.. "bitbucket.org"u8],
        [.. "twitter.com"u8],
        [.. "x.com"u8],
        [.. "youtube.com"u8],
        [.. "www.youtube.com"u8],
        [.. "youtu.be"u8],
        [.. "youtube-nocookie.com"u8],
        [.. "www.youtube-nocookie.com"u8],
        [.. "vimeo.com"u8],
        [.. "www.vimeo.com"u8],
        [.. "player.vimeo.com"u8],
        [.. "onedrive.live.com"u8],
        [.. "web.microsoftstream.com"u8],
        [.. "videoindexer.ai"u8],
        [.. "www.videoindexer.ai"u8],
        [.. "vi.azure.com"u8],
        [.. "amp.azure.net"u8],
        [.. "loom.com"u8],
        [.. "www.loom.com"u8],
        [.. "dailymotion.com"u8],
        [.. "www.dailymotion.com"u8],
        [.. "dai.ly"u8],
        [.. "geo.dailymotion.com"u8],
        [.. "twitch.tv"u8],
        [.. "www.twitch.tv"u8],
        [.. "player.twitch.tv"u8],
        [.. "clips.twitch.tv"u8],
        [.. "wistia.com"u8],
        [.. "fast.wistia.net"u8],
        [.. "fast.wistia.com"u8],
        [.. "watch.cloudflarestream.com"u8],
        [.. "iframe.cloudflarestream.com"u8],
        [.. "videodelivery.net"u8],
        [.. "iframe.videodelivery.net"u8],
        [.. "drive.google.com"u8],
        [.. "bilibili.com"u8],
        [.. "www.bilibili.com"u8],
        [.. "player.bilibili.com"u8],
        [.. "share.vidyard.com"u8],
        [.. "play.vidyard.com"u8],
        [.. "video.vidyard.com"u8],
        [.. "stackoverflow.com"u8]
    ];

    /// <summary>Gets the option set with all defaults populated.</summary>
    public static PrivacyOptions Default { get; } = new(
        true,
        [.. "assets/external"u8],
        DefaultDownloadParallelism,
        TimeSpan.FromSeconds(DefaultDownloadTimeoutSeconds),
        WellKnownHostsToSkip,
        [],
        false,
        [.. "privacy-audit.json"u8],
        true,
        false,
        true,
        false,
        [],
        DefaultMaxRetries,
        [],
        [],
        false,
        [.. "csp-hashes.json"u8]);
}
