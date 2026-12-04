// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Analytics;

namespace NuStreamDocs.Benchmarks;

/// <summary>Separates analytics setup costs from writing a tracking tag for each page.</summary>
[DebuggerDisplay("AnalyticsBenchmarks: Provider={Provider}, UseProxy={UseProxy}")]
[ShortRunJob]
[MemoryDiagnoser]
public class AnalyticsBenchmarks
{
    /// <summary>Capacity for the longest provider's output, including its inline script.</summary>
    private const int HeadCapacity = 512;

    /// <summary>Options shared by configuration and page-head emission.</summary>
    private AnalyticsOptions _options = null!;

    /// <summary>Configured plugin reused across page heads.</summary>
    private AnalyticsPlugin _plugin = null!;

    /// <summary>Reusable destination for the tracking markup.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the provider whose tags are emitted.</summary>
    [ParamsAllValues]
    public AnalyticsProvider Provider { get; set; }

    /// <summary>Gets or sets whether to use a site-relative path instead of the provider address.</summary>
    [Params(false, true)]
    public bool UseProxy { get; set; }

    /// <summary>Prepares valid provider options without making network requests.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var siteId = Provider switch
        {
            AnalyticsProvider.CloudflareWebAnalytics => "12a34b56c78d90ef12a34b56c78d90ef"u8,
            AnalyticsProvider.GoogleAnalytics => "G-A1B2C3D4E5"u8,
            AnalyticsProvider.Plausible => "docs.example.test,guide.example.test"u8,
            AnalyticsProvider.Umami => "36e829c7-1d89-4aa9-8470-2a9e8ba4dd7b"u8,
            _ => "ABCDEFGH"u8,
        };
        _options = new(Provider, [.. siteId], UseProxy ? [.. "/assets/analytics.js"u8] : []);
        _plugin = new(_options);
        _output = new(HeadCapacity);
    }

    /// <summary>Validates the selected provider options and creates the plugin.</summary>
    /// <returns>The configured plugin.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public AnalyticsPlugin Configure() => new(_options);

    /// <summary>Writes the provider's tracking markup into a reused page-head buffer.</summary>
    /// <returns>The number of bytes written.</returns>
    [Benchmark]
    public int WritePageHead()
    {
        _output.ResetWrittenCount();
        _plugin.WriteHeadExtra(_output);
        return _output.WrittenCount;
    }
}
