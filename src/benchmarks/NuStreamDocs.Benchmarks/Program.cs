// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics.Tracing;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Running;

namespace NuStreamDocs.Benchmarks;

/// <summary>Benchmark host entry point.</summary>
public static class Program
{
    /// <summary>Runs the BenchmarkDotNet switcher against this assembly.</summary>
    /// <param name="args">Switcher command-line arguments.</param>
    /// <returns>Nonzero if validation or an executed benchmark failed.</returns>
    public static int Main(string[] args)
    {
        var collectTrace = args is ["--eventpipe", ..];
        var config = collectTrace
            ? DefaultConfig.Instance.AddDiagnoser(new EventPipeProfiler(
                EventPipeProfile.GcVerbose,
                [new("Microsoft-DotNETCore-SampleProfiler", EventLevel.Informational)]))
            : DefaultConfig.Instance;
        var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(collectTrace ? args[1..] : args, config);
        foreach (var summary in summaries)
        {
            if (summary.HasCriticalValidationErrors)
            {
                return 1;
            }

            foreach (var report in summary.Reports)
            {
                if (!report.Success)
                {
                    return 1;
                }
            }
        }

        return 0;
    }
}
