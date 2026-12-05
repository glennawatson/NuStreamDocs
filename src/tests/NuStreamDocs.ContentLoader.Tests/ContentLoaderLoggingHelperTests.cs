// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using NuStreamDocs.ContentLoader.Logging;
using NuStreamDocs.Tests;

namespace NuStreamDocs.ContentLoader.Tests;

/// <summary>Checks the diagnostics delivered by <see cref="ContentLoaderLoggingHelper"/>.</summary>
public class ContentLoaderLoggingHelperTests
{
    /// <summary>Page Count used by the diagnostic.</summary>
    private const int PageCount = 2;

    /// <summary>Checks event filtering, severity, identity, and formatted values.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ProducedEventIdentifiesTheLoaderAndPageCount() =>
        RecordingDiagnosticLogger.AssertEventAsync(
            static logger => ContentLoaderLoggingHelper.LogLoaderProduced(logger, "feed", PageCount),
            LogLevel.Information,
            nameof(ContentLoaderLoggingHelper.LogLoaderProduced),
            "Content loader 'feed' produced 2 page(s)");
}
