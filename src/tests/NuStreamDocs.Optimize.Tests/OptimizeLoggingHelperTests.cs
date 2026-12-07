// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.Logging;
using NuStreamDocs.Optimize.Logging;
using NuStreamDocs.Tests;

namespace NuStreamDocs.Optimize.Tests;

/// <summary>Checks the diagnostics delivered by <see cref="OptimizeLoggingHelper"/>.</summary>
public class OptimizeLoggingHelperTests
{
    /// <summary>Original Bytes used by the diagnostic.</summary>
    private const int OriginalBytes = 3;

    /// <summary>Compressed Bytes used by the diagnostic.</summary>
    private const int CompressedBytes = 2;

    /// <summary>Minified Files used by the diagnostic.</summary>
    private const int MinifiedFiles = 2;

    /// <summary>Bytes Saved used by the diagnostic.</summary>
    private const int BytesSaved = 3;

    /// <summary>Checks event filtering, severity, identity, and formatted values.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    public async Task FileDiagnosticsReportDecisionsAndSizeChanges()
    {
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => OptimizeLoggingHelper.LogFileProcessed(logger, "site.css", OriginalBytes, CompressedBytes),
            LogLevel.Debug,
            nameof(OptimizeLoggingHelper.LogFileProcessed),
            "Optimize processed site.css: 3 -> 2 bytes");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => OptimizeLoggingHelper.LogFileSkipped(logger, "site.css", "unchanged"),
            LogLevel.Debug,
            nameof(OptimizeLoggingHelper.LogFileSkipped),
            "Optimize skipped site.css: unchanged");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => OptimizeLoggingHelper.LogAssetMinifyComplete(logger, MinifiedFiles, BytesSaved),
            LogLevel.Information,
            nameof(OptimizeLoggingHelper.LogAssetMinifyComplete),
            "Asset minify complete: 2 file(s) minified, 3 byte(s) saved");
    }
}
