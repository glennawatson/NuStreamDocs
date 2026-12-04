// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Logging;

namespace NuStreamDocs.Tests;

/// <summary>Coverage for LogInvokerHelper overloads.</summary>
public class LogInvokerHelperTests
{
    /// <summary>Projection Input used by the test cases.</summary>
    private const int ProjectionInput = 2;

    /// <summary>Expected Calls used by the test cases.</summary>
    private const int ExpectedCalls = 21;

    /// <summary>Projection Multiplier used by the test cases.</summary>
    private const int ProjectionMultiplier = 10;

    /// <summary>Unexpected Call Count used by the test cases.</summary>
    private const int UnexpectedCallCount = 99;

    /// <summary>One-arg overload runs the action when logging is enabled.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OneArgInvokes()
    {
        var ran = false;
        LogInvokerHelper.Invoke(new EnabledLogger(), LogLevel.Information, "x", (_, _) => ran = true);
        await Assert.That(ran).IsTrue();
    }

    /// <summary>One-arg overload skips the action when logging is disabled.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OneArgSkipsWhenDisabled()
    {
        var ran = false;
        LogInvokerHelper.Invoke(NullLogger.Instance, LogLevel.Information, "x", (_, _) => ran = true);
        await Assert.That(ran).IsFalse();
    }

    /// <summary>The two-argument overload passes both values only when logging is enabled.</summary>
    /// <param name="enabled">Whether the requested level is enabled.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TwoArgsRespectLogLevel(bool enabled)
    {
        ILogger logger = enabled ? new EnabledLogger() : NullLogger.Instance;
        var result = string.Empty;
        LogInvokerHelper.Invoke(logger, LogLevel.Information, "plug", "in", (_, first, second) => result = first + second);
        await Assert.That(result).IsEqualTo(enabled ? "plugin" : string.Empty);
    }

    /// <summary>UTF-8 plugin names match their textual log messages.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PluginLogsDecodeUtf8OnlyWhenEnabled()
    {
        var logger = new EnabledLogger();
        var name = "Éditeur"u8;
        BuildPipelineLoggingHelper.LogPluginConfigure(logger, name);
        BuildPipelineLoggingHelper.LogPluginFinalize(logger, name);
        PluginTimingLoggingHelper.LogPluginTimingRow(logger, name, 1);
        PluginTimingLoggingHelper.LogPluginTimingRow(NullLogger.Instance, name, 1);

        await Assert.That(logger.Messages[0]).IsEqualTo("Configuring plugin: Éditeur");
        await Assert.That(logger.Messages[1]).IsEqualTo("Finalizing plugin: Éditeur");
        await Assert.That(logger.Messages[^1]).Contains("Éditeur");
    }

    /// <summary>Projection overload runs the projection only when logging is enabled.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ProjectionRunsWhenEnabled()
    {
        var calls = 0;
        LogInvokerHelper.Invoke(
            new EnabledLogger(),
            LogLevel.Information,
            "k",
            1,
            ProjectionInput,
            ProjectEnabled,
            (_, _, _, p) => calls += p);

        await Assert.That(calls).IsEqualTo(ExpectedCalls);
        return;

        int ProjectEnabled(int x)
        {
            calls++;
            return x * ProjectionMultiplier;
        }
    }

    /// <summary>Projection overload skips the projection when logging is disabled.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ProjectionSkippedWhenDisabled()
    {
        var calls = 0;
        LogInvokerHelper.Invoke(
            NullLogger.Instance,
            LogLevel.Information,
            "k",
            1,
            ProjectionInput,
            ProjectDisabled,
            (_, _, _, _) => calls = 1);

        await Assert.That(calls).IsEqualTo(0);
        return;

        int ProjectDisabled(int x)
        {
            calls = UnexpectedCallCount;
            return x;
        }
    }

    /// <summary>Logger that always reports enabled and records the messages it receives.</summary>
    private sealed class EnabledLogger : ILogger
    {
        /// <summary>Gets formatted log messages in arrival order.</summary>
        public List<string> Messages { get; } = [];

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull =>
            null;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
