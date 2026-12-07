// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Redirects;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures redirect and header file formatting without filesystem work.</summary>
[DebuggerDisplay("RedirectFileWriterBenchmarks: RuleCount={RuleCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class RedirectFileWriterBenchmarks
{
    /// <summary>Upper bound on the encoded fixture bytes per rule.</summary>
    private const int OutputBytesPerRule = 256;

    /// <summary>Unsorted redirect rules with both permanent and temporary statuses.</summary>
    private RedirectRule[] _redirects = [];

    /// <summary>Header rule blocks for site asset families.</summary>
    private HeaderRule[] _headers = [];

    /// <summary>Destination for one formatter invocation.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the number of rules passed to each formatter.</summary>
    [Params(0, 32, 512)]
    public int RuleCount { get; set; }

    /// <summary>Builds rule sets and reserves room for either formatted file.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _redirects = new RedirectRule[RuleCount];
        _headers = new HeaderRule[RuleCount];
        byte[][] headerLines = [[.. "Cache-Control: public, max-age=604800"u8], [.. "X-Content-Type-Options: nosniff"u8]];
        for (var index = 0; index < RuleCount; index++)
        {
            var route = RuleCount - index;
            _redirects[index] = new(
                Encoding.UTF8.GetBytes(StringCompose.ConcatInt("/old/guide-", route, "/")),
                Encoding.UTF8.GetBytes(StringCompose.ConcatInt("/guide/", route, "/")),
                (index & 1) is 0);
            _headers[index] = new(Encoding.UTF8.GetBytes(StringCompose.ConcatInt("/assets/family-", route, "/*")), headerLines);
        }

        _output = new(Math.Max(1, RuleCount * OutputBytesPerRule));
    }

    /// <summary>Sorts and formats redirect rules for hosting platforms that read <c>_redirects</c>.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [Benchmark]
    public int WriteRedirectsFile()
    {
        _output.ResetWrittenCount();
        RedirectFileWriter.WriteRedirectsFile(_redirects, _output);
        return _output.WrittenCount;
    }

    /// <summary>Formats asset header blocks for hosting platforms that read <c>_headers</c>.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [Benchmark]
    public int WriteHeadersFile()
    {
        _output.ResetWrittenCount();
        HeadersFileWriter.WriteHeadersFile(_headers, _output);
        return _output.WrittenCount;
    }

    /// <summary>Writes the seven built-in rules followed by any authored rules.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [Benchmark]
    public int WriteHeadersWithDefaults()
    {
        _output.ResetWrittenCount();
        HeadersFileWriter.WriteHeadersFile(_headers, _output, includeDefaults: true);
        return _output.WrittenCount;
    }
}
