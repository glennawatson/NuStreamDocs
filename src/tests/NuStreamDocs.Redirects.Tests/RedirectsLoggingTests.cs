// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Redirects.Logging;
using NuStreamDocs.Tests;

namespace NuStreamDocs.Redirects.Tests;

/// <summary>Checks the diagnostics delivered by <see cref="RedirectsLogging"/>.</summary>
public class RedirectsLoggingTests
{
    /// <summary>Ignored Redirect Event Id used by the diagnostic.</summary>
    private const int IgnoredRedirectEventId = 3;

    /// <summary>Checks event filtering, severity, identity, and formatted values.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task InvalidRedirectReportsTheRejectedSource() =>
        RecordingDiagnosticLogger.AssertEventAsync(
            static logger => RedirectsLogging.LogIgnoredRedirect(logger, "/old"),
            LogLevel.Warning,
            nameof(RedirectsLogging.LogIgnoredRedirect),
            "Ignored a redirect with an empty source or destination (source='/old')",
            IgnoredRedirectEventId);
}
