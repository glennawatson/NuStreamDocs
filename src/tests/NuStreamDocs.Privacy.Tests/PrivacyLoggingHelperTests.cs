// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.Logging;
using NuStreamDocs.Privacy.Logging;
using NuStreamDocs.Tests;

namespace NuStreamDocs.Privacy.Tests;

/// <summary>Checks the diagnostics delivered by <see cref="PrivacyLoggingHelper"/>.</summary>
public class PrivacyLoggingHelperTests
{
    /// <summary>External Assets used by the diagnostic.</summary>
    private const int ExternalAssets = 2;

    /// <summary>Localized Assets used by the diagnostic.</summary>
    private const int LocalizedAssets = 3;

    /// <summary>Cached Assets used by the diagnostic.</summary>
    private const int CachedAssets = 2;

    /// <summary>Audited Urls used by the diagnostic.</summary>
    private const int AuditedUrls = 2;

    /// <summary>Checks event filtering, severity, identity, and formatted values.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    public async Task LocalizationDiagnosticsIdentifySourcesDestinationsAndResults()
    {
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => PrivacyLoggingHelper.LogLocalizationStart(logger, ExternalAssets, "site"),
            LogLevel.Information,
            nameof(PrivacyLoggingHelper.LogLocalizationStart),
            "Privacy localization starting: 2 external asset(s) for site");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => PrivacyLoggingHelper.LogDownloadSuccess(logger, "https://assets.test/font", "font.woff"),
            LogLevel.Debug,
            nameof(PrivacyLoggingHelper.LogDownloadSuccess),
            "Privacy downloaded https://assets.test/font -> font.woff");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => PrivacyLoggingHelper.LogDownloadFailure(logger, "https://assets.test/font", "font.woff"),
            LogLevel.Warning,
            nameof(PrivacyLoggingHelper.LogDownloadFailure),
            "Privacy download failed for https://assets.test/font (target font.woff)");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => PrivacyLoggingHelper.LogFinalizeSummary(logger, LocalizedAssets, 1, CachedAssets),
            LogLevel.Information,
            nameof(PrivacyLoggingHelper.LogFinalizeSummary),
            "Privacy finalize: 3 localized, 1 failed, 2 cached");
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => PrivacyLoggingHelper.LogAuditWrite(logger, "audit.json", AuditedUrls),
            LogLevel.Information,
            nameof(PrivacyLoggingHelper.LogAuditWrite),
            "Privacy audit manifest written to audit.json with 2 URL(s)");
    }
}
