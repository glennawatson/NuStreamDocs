// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Search.Logging;
using NuStreamDocs.Tests;

namespace NuStreamDocs.Search.Tests;

/// <summary>Checks the diagnostics delivered by <see cref="SearchLoggingHelper"/>.</summary>
public class SearchLoggingHelperTests
{
    /// <summary>Structured log fields are indexable up to their advertised count.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    public async Task StructuredFieldsExposeValuesAndRejectOutOfRangeIndices()
    {
        var logger = new RecordingDiagnosticLogger();
        SearchLoggingHelper.LogIndexBuildStart(logger, 1, "lunr"u8, "index");

        var fields = logger.Fields;
        await Assert.That(fields[0]).IsEqualTo(new("DocumentCount", 1));
        await Assert.That(fields[^1].Key).IsEqualTo("{OriginalFormat}");
        await Assert.That(() => fields[fields.Count]).Throws<IndexOutOfRangeException>();
    }
}
