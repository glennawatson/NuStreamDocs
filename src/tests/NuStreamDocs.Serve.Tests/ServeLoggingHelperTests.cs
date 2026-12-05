// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Serve.Logging;
using NuStreamDocs.Tests;

namespace NuStreamDocs.Serve.Tests;

/// <summary>Checks the diagnostics delivered by <see cref="ServeLoggingHelper"/>.</summary>
public class ServeLoggingHelperTests
{
    /// <summary>Watch Error Event Id used by the diagnostic.</summary>
    private const int WatchErrorEventId = 8007;

    /// <summary>Checks event filtering, severity, identity, and formatted values.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    public async Task RecoveredWatcherReportsTheOriginalException()
    {
        var failure = new IOException("Watcher buffer overflow.");
        await RecordingDiagnosticLogger.AssertEventAsync(
            logger => ServeLoggingHelper.LogWatchError(logger, failure),
            LogLevel.Warning,
            nameof(ServeLoggingHelper.LogWatchError),
            "Watcher error \u2014 the FileSystemWatcher self-recovered",
            WatchErrorEventId,
            failure);
    }
}
