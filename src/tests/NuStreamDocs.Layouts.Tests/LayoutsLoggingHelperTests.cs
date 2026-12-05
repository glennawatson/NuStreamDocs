// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.Logging;
using NuStreamDocs.Layouts.Logging;
using NuStreamDocs.Tests;

namespace NuStreamDocs.Layouts.Tests;

/// <summary>Checks the diagnostics delivered by <see cref="LayoutsLoggingHelper"/>.</summary>
public class LayoutsLoggingHelperTests
{
    /// <summary>Include Depth used by the diagnostic.</summary>
    private const int IncludeDepth = 2;

    /// <summary>Missing Variable Event Id used by the diagnostic.</summary>
    private const int MissingVariableEventId = 9202;

    /// <summary>Include Depth Exceeded Event Id used by the diagnostic.</summary>
    private const int IncludeDepthExceededEventId = 9203;

    /// <summary>Missing Include Event Id used by the diagnostic.</summary>
    private const int MissingIncludeEventId = 9204;

    /// <summary>Unsupported Tag Event Id used by the diagnostic.</summary>
    private const int UnsupportedTagEventId = 9205;

    /// <summary>Super Outside Block Event Id used by the diagnostic.</summary>
    private const int SuperOutsideBlockEventId = 9206;

    /// <summary>Checks event filtering, severity, identity, and formatted values.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    public async Task WarningsIdentifyTemplateErrorsAndRecovery()
    {
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => LayoutsLoggingHelper.LogMissingVariable(logger, "title"),
            LogLevel.Warning,
            nameof(LayoutsLoggingHelper.LogMissingVariable),
            "Layouts: no value for {{ title }}; emitting empty string",
            MissingVariableEventId);
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => LayoutsLoggingHelper.LogIncludeDepthExceeded(logger, IncludeDepth, "card.html"),
            LogLevel.Warning,
            nameof(LayoutsLoggingHelper.LogIncludeDepthExceeded),
            "Layouts: include depth 2 exceeded at card.html; expansion stopped",
            IncludeDepthExceededEventId);
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => LayoutsLoggingHelper.LogMissingInclude(logger, "card.html"),
            LogLevel.Warning,
            nameof(LayoutsLoggingHelper.LogMissingInclude),
            "Layouts: include target card.html not found; skipping",
            MissingIncludeEventId);
        await RecordingDiagnosticLogger.AssertEventAsync(
            static logger => LayoutsLoggingHelper.LogUnsupportedTag(logger, "loop"),
            LogLevel.Warning,
            nameof(LayoutsLoggingHelper.LogUnsupportedTag),
            "Layouts: unsupported tag {% loop %}; passed through verbatim",
            UnsupportedTagEventId);
        await RecordingDiagnosticLogger.AssertEventAsync(
            LayoutsLoggingHelper.LogSuperOutsideBlock,
            LogLevel.Warning,
            nameof(LayoutsLoggingHelper.LogSuperOutsideBlock),
            "Layouts: {{ super() }} called outside an overriding block; emitting empty string",
            SuperOutsideBlockEventId);
    }
}
