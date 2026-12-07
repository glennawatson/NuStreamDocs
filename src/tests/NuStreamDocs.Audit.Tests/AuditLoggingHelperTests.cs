// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Audit.Logging;
using NuStreamDocs.Tests;

namespace NuStreamDocs.Audit.Tests;

/// <summary>Checks the diagnostics delivered by <see cref="AuditLoggingHelper"/>.</summary>
public class AuditLoggingHelperTests
{
    /// <summary>Structured log fields are indexable up to their advertised count.</summary>
    /// <returns>The asynchronous assertions.</returns>
    [Test]
    public async Task StructuredFieldsExposeValuesAndRejectOutOfRangeIndices()
    {
        var logger = new RecordingDiagnosticLogger();
        AuditLoggingHelper.LogAuditComplete(logger, 1, 0);

        var fields = logger.Fields;
        await Assert.That(fields[0]).IsEqualTo(new("PageCount", 1));
        await Assert.That(fields[^1].Key).IsEqualTo("{OriginalFormat}");
        await Assert.That(() => fields[fields.Count]).Throws<IndexOutOfRangeException>();
    }
}
