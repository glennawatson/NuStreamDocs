// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using CsCheck;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Versions.Tests;

/// <summary>End-to-end tests for <c>VersionsPlugin</c>.</summary>
public class VersionsPluginTests
{
    /// <summary>Version published by the plugin fixture.</summary>
    private const string PublishedVersion = "0.4.2";

    /// <summary>Publishing two sibling sites and replacing either release updates only that entry in their shared manifest.</summary>
    /// <param name="cancellationToken">Cancels all generated builds and manifest reads.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedRebuildsPreserveSiblingVersionEntries(CancellationToken cancellationToken)
    {
        const int Samples = 16;
        const int MaxLength = 16;
        return Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaxLength], Gen.Bool).SampleAsync(
            async (word, replaceFirst) =>
            {
                var temp = Directory.CreateTempSubdirectory();
                try
                {
                    var docs = temp.CreateSubdirectory("docs");
                    var parent = temp.CreateSubdirectory("releases");
                    await File.WriteAllTextAsync(Path.Combine(docs.FullName, "index.md"), "# Release", cancellationToken);
                    var replaced = replaceFirst ? 0 : 1;
                    string[] versions = [$"stable-{word}", $"preview-{word}"];
                    foreach (var step in new[] { 0, 1, replaced })
                    {
                        var output = Path.Combine(parent.FullName, versions[step]);
                        var updating = Directory.Exists(output);
                        var title = updating ? $"Revised \"{word}\"" : versions[step];
                        var options = updating ? new VersionOptions(versions[step], title, [Encoding.UTF8.GetBytes($"alias-{word}")]) : new VersionOptions(versions[step], title);
                        await new DocBuilder().WithInput(docs.FullName).WithOutput(output).UseVersions(options).BuildAsync(cancellationToken);
                    }

                    await using var file = File.OpenRead(Path.Combine(parent.FullName, "versions.json"));
                    using var json = await JsonDocument.ParseAsync(file, cancellationToken: cancellationToken);
                    var entries = json.RootElement;
                    if (entries.GetArrayLength() != versions.Length)
                    {
                        return false;
                    }

                    for (var i = 0; i < versions.Length; i++)
                    {
                        var entry = entries[i];
                        var aliases = entry.GetProperty("aliases"u8);
                        if (entry.GetProperty("version"u8).GetString() != versions[i] || entry.GetProperty("title"u8).GetString() != (i == replaced ? $"Revised \"{word}\"" : versions[i])
                            || (i == replaced ? aliases.GetArrayLength() != 1 || aliases[0].GetString() != $"alias-{word}" : aliases.GetArrayLength() != 0))
                        {
                            return false;
                        }
                    }

                    return true;
                }
                finally
                {
                    temp.Delete(true);
                }
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }

    /// <summary>OnFinalize writes the manifest into the parent of the output root.</summary>
    /// <param name="cancellationToken">Cancels the finalize operation.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task OnFinalizeWritesManifest(CancellationToken cancellationToken)
    {
        const int ExpectedLogCount = 2;
        var siteRoot = Path.Combine(
            Path.GetTempPath(),
            $"smd-vplugin-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
        var versionRoot = Path.Combine(siteRoot, PublishedVersion);
        _ = Directory.CreateDirectory(versionRoot);

        try
        {
            RecordingLogger logger = new();
            VersionsPlugin plugin = new(VersionOptions.Latest(PublishedVersion, "0.4 (latest)"), logger);
            BuildFinalizeContext context = new(versionRoot, []);
            await plugin.FinalizeAsync(context, cancellationToken);

            var entries = VersionsManifest.Read(siteRoot);
            await Assert.That(entries.Count).IsEqualTo(1);
            await Assert.That(entries[0].Version).IsEqualTo(PublishedVersion);
            await Assert.That(Encoding.UTF8.GetString(entries[0].Aliases[0])).IsEqualTo("latest");

            var manifestPath = Path.Combine(siteRoot, VersionsManifest.FileName);
            await Assert.That(logger.Records.Count).IsEqualTo(ExpectedLogCount);
            await Assert.That(logger.Records[0]).IsEqualTo((LogLevel.Debug, $"Read versions manifest from {manifestPath}: 0 version(s)"));
            await Assert.That(logger.Records[1]).IsEqualTo((LogLevel.Information, $"Wrote versions manifest to {manifestPath}: 1 version(s)"));
        }
        finally
        {
            Directory.Delete(siteRoot, true);
        }
    }

    /// <summary>Skips publishing when the output is at a filesystem root with no parent.</summary>
    /// <param name="cancellationToken">Cancels the finalize operation.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FinalizeAsync_AtFileSystemRoot_DoesNotPublish(CancellationToken cancellationToken)
    {
        var outputRoot = Path.GetPathRoot(Path.GetTempPath());
        RecordingLogger logger = new();
        VersionsPlugin plugin = new(new(PublishedVersion, "Stable"), logger);

        await plugin.FinalizeAsync(new(outputRoot, []), cancellationToken);

        await Assert.That(logger.Records).IsEmpty();
    }

    /// <summary>A second build for the same version updates the existing entry rather than appending.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SecondBuildUpdatesEntry()
    {
        var siteRoot = Path.Combine(
            Path.GetTempPath(),
            $"smd-vplugin-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
        var versionRoot = Path.Combine(siteRoot, PublishedVersion);
        _ = Directory.CreateDirectory(versionRoot);

        try
        {
            VersionsPlugin first = new(new(PublishedVersion, "0.4 (initial)"));
            VersionsPlugin second = new(new(PublishedVersion, "0.4 (refreshed)", [[.. "latest"u8]]));
            BuildFinalizeContext context = new(versionRoot, []);

            await first.FinalizeAsync(context, CancellationToken.None);
            await second.FinalizeAsync(context, CancellationToken.None);

            var entries = VersionsManifest.Read(siteRoot);
            await Assert.That(entries.Count).IsEqualTo(1);
            await Assert.That(entries[0].Title).IsEqualTo("0.4 (refreshed)");
            await Assert.That(entries[0].Aliases.Count).IsEqualTo(1);
        }
        finally
        {
            Directory.Delete(siteRoot, true);
        }
    }

    /// <summary>Captures enabled diagnostics emitted by the plugin.</summary>
    private sealed class RecordingLogger : ILogger
    {
        /// <summary>Gets emitted log levels and messages in order.</summary>
        public List<(LogLevel Level, string Message)> Records { get; } = [];

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            Records.Add((logLevel, formatter(state, exception)));
        }
    }
}
