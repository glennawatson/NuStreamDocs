// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Privacy;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures construction, not throwing or stack unwinding.</summary>
[DebuggerDisplay("Privacy failures: {Failures}, URL length {UrlLength}")]
[ShortRunJob]
[MemoryDiagnoser]
public class PrivacyFailureMessageBenchmarks
{
    /// <summary>Failed URLs prepared outside the measured call.</summary>
    private string[] _urls = [];

    /// <summary>Gets or sets the number of failed assets.</summary>
    [Params(0, 1, 12)]
    public int Failures { get; set; }

    /// <summary>Gets or sets the length of the URL in the message.</summary>
    [Params(0, 48, 4097)]
    public int UrlLength { get; set; }

    /// <summary>Prepares one set of failed assets.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _urls = new string[Failures];
        string url = new('x', UrlLength);
        Array.Fill(_urls, url);
    }

    /// <summary>Creates an exception containing the formatted failure message.</summary>
    /// <returns>The exception seen by the caller.</returns>
    [Benchmark]
    public PrivacyDownloadException FormatFailedUrls() => new(_urls);
}
