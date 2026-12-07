// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Macros.Tests;

/// <summary>Tests the macro plugin's entry points and diagnostics.</summary>
public class MacrosPluginTests
{
    /// <summary>The normal-priority plugin only requests a rewrite for candidate markers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MacroPluginAdvertisesItsRewriteGate()
    {
        MacrosPlugin plugin = new();
        await Assert.That(plugin.Name.SequenceEqual("macros"u8)).IsTrue();
        await Assert.That(plugin.PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.NeedsRewrite("A paragraph without macros."u8)).IsFalse();
        await Assert.That(plugin.NeedsRewrite("Hello {{ name }}"u8)).IsTrue();
    }

    /// <summary>Empty and ordinary Markdown are copied unchanged with an active variables map.</summary>
    /// <param name="source">A page that does not contain a macro.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("Some plain text.")]
    public async Task NoMarkerPreservesPage(string source)
    {
        MacrosPlugin plugin = new(MacrosOptions.Default.WithVariable("name", "Ada"));
        ArrayBufferWriter<byte> writer = new();
        PagePreRenderContext context = new("p.md", Encoding.UTF8.GetBytes(source), writer);
        plugin.PreRender(in context);
        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo(source);
    }

    /// <summary>A missing macro is left in place and its name is reported when warnings are enabled.</summary>
    /// <param name="warn">Whether to report unknown names.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task MissingMacroReportsItsNameWithoutDiscardingMarkup(bool warn)
    {
        var options = MacrosOptions.Default.WithVariable("known", "Ada") with { WarnOnMissing = warn };
        WarningLogger logger = new();
        MacrosPlugin plugin = new(options, logger);
        ArrayBufferWriter<byte> writer = new();
        PagePreRenderContext context = new("p.md", "{{known}} {{unknown}}"u8, writer);
        plugin.PreRender(in context);
        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo("Ada {{unknown}}");
        await Assert.That(logger.WarningCount).IsEqualTo(warn ? 1 : 0);
        if (warn)
        {
            await Assert.That(logger.Message).Contains("unknown");
        }
    }

    /// <summary>Records the macro warnings this test enables.</summary>
    private sealed class WarningLogger : ILogger
    {
        /// <summary>Gets the number of warnings logged.</summary>
        public int WarningCount { get; private set; }

        /// <summary>Gets the most recent warning message.</summary>
        public string Message { get; private set; } = string.Empty;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel) => logLevel is LogLevel.Warning;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            WarningCount++;
            Message = formatter(state, exception);
        }
    }
}
