// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

namespace NuStreamDocs.ContentLoader.Tests;

/// <summary>Captures the structured fields reported by a failed content fetch.</summary>
internal sealed class FetchFailureLogger : ILogger
{
    /// <summary>Fields from the latest error event.</summary>
    private IReadOnlyList<KeyValuePair<string, object?>> _fields = [];

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Error;

    /// <inheritdoc/>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (logLevel == LogLevel.Error && state is IReadOnlyList<KeyValuePair<string, object?>> fields)
        {
            _fields = fields;
        }
    }

    /// <summary>Checks that the error identifies the failed request and its transport error.</summary>
    /// <param name="loader">Expected loader name.</param>
    /// <param name="url">Requested URL.</param>
    /// <param name="failure">Exception returned to the caller.</param>
    /// <returns>The asynchronous assertions.</returns>
    internal async Task AssertFailureAsync(string loader, string url, ContentLoaderException? failure)
    {
        var reason = failure?.InnerException?.Message;
        await Assert.That(reason).IsNotNull();
        await Assert.That(_fields).Contains(new KeyValuePair<string, object?>("Loader", loader));
        await Assert.That(_fields).Contains(new KeyValuePair<string, object?>("Url", url));
        await Assert.That(_fields).Contains(new KeyValuePair<string, object?>("Reason", reason));
    }
}
