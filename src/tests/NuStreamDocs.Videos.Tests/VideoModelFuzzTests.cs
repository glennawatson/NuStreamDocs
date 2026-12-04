// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Videos.Tests;

/// <summary>Models provider selection, time offsets and where video links can be rewritten.</summary>
public sealed class VideoModelFuzzTests
{
    /// <summary>Seed for generated URLs and Markdown inputs.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Samples per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum generated identifier length.</summary>
    private const int MaxIdLength = 24;

    /// <summary>Highest generated hours, beyond the signed and unsigned 32-bit seconds limits.</summary>
    private const int MaxHours = 1_300_000;

    /// <summary>Largest generated minute or second field.</summary>
    private const int MaxMinutesOrSeconds = 59;

    /// <summary>Seconds in one minute.</summary>
    private const int SecondsPerMinute = 60;

    /// <summary>Seconds in one hour.</summary>
    private const int SecondsPerHour = SecondsPerMinute * SecondsPerMinute;

    /// <summary>Recognized provider flags, ordered to match the representative URLs.</summary>
    private static readonly VideoProviders[] ProviderFlags =
    [
        VideoProviders.YouTube, VideoProviders.Vimeo, VideoProviders.OneDrive, VideoProviders.SharePointStream,
        VideoProviders.Azure, VideoProviders.Loom, VideoProviders.Dailymotion, VideoProviders.Twitch,
        VideoProviders.Wistia, VideoProviders.CloudflareStream, VideoProviders.GoogleDrive, VideoProviders.Bilibili,
        VideoProviders.Vidyard, VideoProviders.Html5File,
    ];

    /// <summary>Gets generated route-safe video identifiers.</summary>
    private static Gen<string> Ids => Gen.String[Gen.Char.AlphaNumeric, 1, MaxIdLength];

    /// <summary>Valid forms for each enabled provider are rejected when its provider is disabled.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ProviderFlagsDetermineAcceptedUrls() =>
        Gen.Select(Ids, Gen.Int[0, ProviderFlags.Length - 1], Gen.Bool).Sample(
            VerifyProvider,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>YouTube duration fields are combined without wrapping to an unrelated timestamp.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void YoutubeTimestampMatchesCheckedClockModel() =>
        Gen.Select(Gen.Int[0, MaxHours], Gen.Int[0, MaxMinutesOrSeconds], Gen.Int[0, MaxMinutesOrSeconds]).Sample(
            VerifyTimestamp,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Image link syntax may render a video without changing literal code or prose links.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RewriterEmbedsOnlyTheSelectedMarkdownForms() =>
        Gen.Select(Ids, Ids, Gen.Bool).Sample(VerifyRewrite, seed: Seed, iter: Samples, threads: 1);

    /// <summary>Large digit runs and accumulated units cannot wrap to a positive offset.</summary>
    /// <param name="source">Generated watch URL.</param>
    /// <param name="expected">Expected offset, or -1 when rejected.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("https://youtu.be/test?t=4294967297s", -1)]
    [Arguments("https://youtu.be/test?t=2147483647s", int.MaxValue)]
    [Arguments("https://youtu.be/test?t=2147483647s1", -1)]
    public async Task YoutubeDurationBoundsArePreserved(string source, int expected)
    {
        var parsed = VideoUrlParser.TryParse(Encoding.UTF8.GetBytes(source), VideoProviders.YouTube, out var match);
        var actual = match.StartSeconds;
        await Assert.That(parsed).IsTrue();
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>Checks the same representative URL with its provider enabled and disabled.</summary>
    /// <param name="id">Generated video identifier.</param>
    /// <param name="selection">Selected provider index.</param>
    /// <param name="upperScheme">Whether to capitalize the scheme.</param>
    /// <returns>True when flags alone control recognition.</returns>
    private static bool VerifyProvider(string id, int selection, bool upperScheme)
    {
        var scheme = upperScheme ? "HTTPS" : "https";
        string[] routes =
        [
            $"youtu.be/{id}", "vimeo.com/76979871", $"onedrive.live.com/embed?resid={id}!12",
            $"web.microsoftstream.com/video/{id}", $"www.videoindexer.ai/accounts/{id}/videos/video42",
            $"loom.com/share/{id}", $"dai.ly/{id}", "twitch.tv/videos/1987654321",
            $"tutorials.wistia.com/medias/{id}", $"videodelivery.net/{id}/watch", $"drive.google.com/file/d/{id}/view",
            $"www.bilibili.com/video/BV{id}", $"share.vidyard.com/watch/{id}", $"static.example.test/{id}.webm",
        ];
        var url = Encoding.UTF8.GetBytes($"{scheme}://{routes[selection]}");
        var enabled = ProviderFlags[selection];
        var disabled = VideoProviders.All & ~enabled;
        return VideoUrlParser.TryParse(url, enabled, out _)
            && !VideoUrlParser.TryParse(url, disabled, out _);
    }

    /// <summary>Computes the model's expected offset in 64-bit arithmetic.</summary>
    /// <param name="hours">Generated hours.</param>
    /// <param name="minutes">Generated minutes.</param>
    /// <param name="seconds">Generated seconds.</param>
    /// <returns>True when the model agrees with the parsed timestamp.</returns>
    private static bool VerifyTimestamp(int hours, int minutes, int seconds)
    {
        var url = string.Create(CultureInfo.InvariantCulture, $"https://www.youtube.com/watch?v=example&t={hours}H{minutes}m{seconds}s");
        var expected = ((long)hours * SecondsPerHour) + (minutes * SecondsPerMinute) + seconds;
        return VideoUrlParser.TryParse(Encoding.UTF8.GetBytes(url), VideoProviders.YouTube, out var match)
            && match.StartSeconds == (expected is > 0 and <= int.MaxValue ? expected : -1);
    }

    /// <summary>Compares rewritten Markdown with an independently constructed preservation model.</summary>
    /// <param name="title">Generated link title.</param>
    /// <param name="id">Generated video identifier.</param>
    /// <param name="enable">Whether the YouTube provider is enabled.</param>
    /// <returns>True when only the image-style link becomes a player.</returns>
    private static bool VerifyRewrite(string title, string id, bool enable)
    {
        var url = $"https://youtu.be/{id}";
        var inline = $"Watch [{title}]({url}) later.";
        var code = $"`![{title}]({url})`";
        var source = $"{inline}\n\n{code}\n\n![{title}]({url})";
        var options = VideoOptions.Default with { Providers = enable ? VideoProviders.YouTube : VideoProviders.None };
        ArrayBufferWriter<byte> output = new();
        VideoRewriter.Rewrite(Encoding.UTF8.GetBytes(source), output, options, default);
        var actual = Encoding.UTF8.GetString(output.WrittenSpan);
        return enable
            ? actual.StartsWith($"{inline}\n\n{code}\n\n", StringComparison.Ordinal)
              && actual.Contains($"src=\"https://www.youtube-nocookie.com/embed/{id}\"", StringComparison.Ordinal)
              && actual.Contains($"title=\"{title}\"", StringComparison.Ordinal)
            : actual == source;
    }
}
