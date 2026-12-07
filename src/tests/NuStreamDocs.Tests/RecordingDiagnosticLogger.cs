// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

namespace NuStreamDocs.Tests;

/// <summary>Captures formatted diagnostics for tests that enable logging.</summary>
/// <param name="minimumLevel">Lowest enabled log level.</param>
internal sealed class RecordingDiagnosticLogger(LogLevel minimumLevel = LogLevel.Trace) : ILogger
{
    /// <summary>Gets messages in arrival order.</summary>
    internal List<string> Messages { get; } = [];

    /// <summary>Gets the structured fields exposed to providers by the latest event.</summary>
    internal IReadOnlyList<KeyValuePair<string, object?>> Fields { get; private set; } = [];

    /// <summary>Gets or sets the latest event's severity, identifier and exception.</summary>
    private (LogLevel Level, EventId Id, Exception? Exception) LastEvent { get; set; }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsEnabled(LogLevel logLevel) => logLevel >= minimumLevel;

    /// <inheritdoc/>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Fields = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
        LastEvent = (logLevel, eventId, exception);
        Messages.Add(formatter(state, exception));
    }

    /// <summary>Checks the event delivered at the enabled level and that a disabled provider receives nothing.</summary>
    /// <param name="write">Writes the diagnostic under test.</param>
    /// <param name="level">Expected severity.</param>
    /// <param name="name">Expected event name.</param>
    /// <param name="message">Expected formatted message.</param>
    /// <param name="id">Explicit event identifier, when the contract declares one.</param>
    /// <param name="exception">Exception associated with the diagnostic.</param>
    /// <returns>The asynchronous assertions.</returns>
    internal static async Task AssertEventAsync(Action<ILogger> write, LogLevel level, string name, string message, int? id = null, Exception? exception = null)
    {
        var disabled = new RecordingDiagnosticLogger(LogLevel.None);
        write(disabled);
        await Assert.That(disabled.Messages).IsEmpty();

        var enabled = new RecordingDiagnosticLogger(level);
        write(enabled);
        await Assert.That(enabled.Messages).Count().IsEqualTo(1);
        await Assert.That(enabled.Messages[0]).IsEqualTo(message);
        await Assert.That(enabled.LastEvent.Level).IsEqualTo(level);
        await Assert.That(enabled.LastEvent.Id.Name).IsEqualTo(name);
        await Assert.That(enabled.LastEvent.Exception).IsSameReferenceAs(exception);
        await Assert.That(enabled.Fields[^1].Key).IsEqualTo("{OriginalFormat}");
        if (id is { } expectedId)
        {
            await Assert.That(enabled.LastEvent.Id.Id).IsEqualTo(expectedId);
        }
    }
}
