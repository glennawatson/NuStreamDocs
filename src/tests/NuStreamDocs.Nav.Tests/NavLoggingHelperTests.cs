// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Nav.Logging;
using NuStreamDocs.Tests;

namespace NuStreamDocs.Nav.Tests;

/// <summary>Checks the diagnostics delivered by <see cref="NavLoggingHelper"/>.</summary>
public class NavLoggingHelperTests
{
    /// <summary>Nav Rebuild Skipped Event Id used by the diagnostic.</summary>
    private const int NavRebuildSkippedEventId = 4006;

    /// <summary>Checks event filtering, severity, identity, and formatted values.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task SkippedRebuildExplainsTheUnchangedInput() =>
        RecordingDiagnosticLogger.AssertEventAsync(
            NavLoggingHelper.LogNavRebuildSkipped,
            LogLevel.Information,
            nameof(NavLoggingHelper.LogNavRebuildSkipped),
            "Nav rebuild skipped: input tree unchanged (incremental).",
            NavRebuildSkippedEventId);
}
