// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.Logging;
using NuStreamDocs.Logging;

namespace NuStreamDocs.Tests;

/// <summary>Checks the diagnostics delivered by <see cref="BuildPipelineLoggingHelper"/>.</summary>
public class BuildPipelineLoggingHelperTests
{
    /// <summary>Plugin Count used by the diagnostic.</summary>
    private const int PluginCount = 2;

    /// <summary>Page Count used by the diagnostic.</summary>
    private const int PageCount = 3;

    /// <summary>Elapsed Seconds used by the diagnostic.</summary>
    private const double ElapsedSeconds = 0.25;

    /// <summary>Worker Count used by the diagnostic.</summary>
    private const int WorkerCount = 2;

    /// <summary>Asset Count used by the diagnostic.</summary>
    private const int AssetCount = 2;

    /// <summary>Checks event filtering, severity, identity, and formatted values.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    public async Task BuildPhasesReportPathsCountsAndTiming()
    {
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => BuildPipelineLoggingHelper.LogBuildStart(logger, "docs", "site", PluginCount),
            LogLevel.Information,
            nameof(BuildPipelineLoggingHelper.LogBuildStart),
            "Build starting: input=docs output=site plugins=2");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => BuildPipelineLoggingHelper.LogBuildComplete(logger, PageCount, 1, ElapsedSeconds),
            LogLevel.Information,
            nameof(BuildPipelineLoggingHelper.LogBuildComplete),
            "Build complete: 3 page(s) processed, 1 cache hit(s), elapsed=0.250s");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => BuildPipelineLoggingHelper.LogConfigureStart(logger, PluginCount),
            LogLevel.Information,
            nameof(BuildPipelineLoggingHelper.LogConfigureStart),
            "Configuring 2 plugin(s)...");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => BuildPipelineLoggingHelper.LogRenderStart(logger, WorkerCount),
            LogLevel.Information,
            nameof(BuildPipelineLoggingHelper.LogRenderStart),
            "Rendering pages (parallelism=2)...");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => BuildPipelineLoggingHelper.LogRenderComplete(logger, PageCount, ElapsedSeconds),
            LogLevel.Information,
            nameof(BuildPipelineLoggingHelper.LogRenderComplete),
            "Render complete: 3 page(s) in 0.250s");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => BuildPipelineLoggingHelper.LogAssetsCopied(logger, AssetCount),
            LogLevel.Information,
            nameof(BuildPipelineLoggingHelper.LogAssetsCopied),
            "Copied 2 static asset(s) from docs/ to site/");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => BuildPipelineLoggingHelper.LogFinalizeStart(logger, PluginCount),
            LogLevel.Information,
            nameof(BuildPipelineLoggingHelper.LogFinalizeStart),
            "Finalizing 2 plugin(s)...");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => BuildPipelineLoggingHelper.LogPageProcessed(logger, "guide.md", true),
            LogLevel.Debug,
            nameof(BuildPipelineLoggingHelper.LogPageProcessed),
            "Page processed: guide.md (cacheHit=True)");
    }

    /// <summary>Structured log fields are indexable up to their advertised count.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    public async Task StructuredFieldsExposeValuesAndRejectOutOfRangeIndices()
    {
        var logger = new RecordingDiagnosticLogger();
        CachingLoggingHelper.LogCacheEviction(logger, "expiry", 1, 0);

        var fields = logger.Fields;
        await Assert.That(fields[0]).IsEqualTo(new("Reason", "expiry"));
        await Assert.That(fields[^1].Key).IsEqualTo("{OriginalFormat}");
        await Assert.That(() => fields[fields.Count]).Throws<IndexOutOfRangeException>();
    }
}
