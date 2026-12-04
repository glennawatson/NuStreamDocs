// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace NuStreamDocs.Config.MkDocs.Tests;

/// <summary>Direct tests for the shared YAML/TOML → JSON → MkDocsConfig pipeline.</summary>
public class ConfigReaderJsonPipelineTests
{
    /// <summary>Site name written by the test span converter.</summary>
    private const string SyncSiteName = "FromHelper";

    /// <summary>Site name written by the test stream converter.</summary>
    private const string AsyncSiteName = "AsyncHelper";

    /// <summary>The synchronous helper invokes the converter and parses the resulting JSON.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SyncReadInvokesConverterAndParsesJson()
    {
        var config = ConfigReaderJsonPipeline.Read("irrelevant"u8, WriteSiteNameJson);
        await Assert.That(config.SiteName).IsEqualTo(SyncSiteName);
    }

    /// <summary>The async helper invokes the stream converter and parses the JSON.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AsyncReadInvokesConverterAndParsesJson()
    {
        await using MemoryStream stream = new([.. "ignored"u8]);
        var config = await ConfigReaderJsonPipeline.ReadAsync(stream, WriteSiteNameJsonAsync, CancellationToken.None);
        await Assert.That(config.SiteName).IsEqualTo(AsyncSiteName);
    }

    /// <summary>A second read cannot overwrite an unfinished streaming conversion.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ConcurrentReadsKeepIndependentJsonBuffers(CancellationToken cancellationToken)
    {
        var flushed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var streamRead = ConfigReaderJsonPipeline.ReadAsync(
            Stream.Null,
            async (source, json, token) =>
            {
                await WriteSiteNameJsonAsync(source, json, token);
                await json.FlushAsync(token);
                flushed.SetResult();
                await resume.Task.WaitAsync(token);
            },
            cancellationToken);

        MkDocsConfig asyncConfig;
        MkDocsConfig syncConfig;
        try
        {
            await flushed.Task.WaitAsync(cancellationToken);
            syncConfig = ConfigReaderJsonPipeline.Read(default, WriteSiteNameJson);
        }
        finally
        {
            _ = resume.TrySetResult();
            asyncConfig = await streamRead;
        }

        await Assert.That(syncConfig.SiteName).IsEqualTo(SyncSiteName);
        await Assert.That(asyncConfig.SiteName).IsEqualTo(AsyncSiteName);
    }

    /// <summary>Test span converter that emits a fixed site_name JSON document.</summary>
    /// <param name="source">Ignored source span.</param>
    /// <param name="json">Target JSON writer.</param>
    private static void WriteSiteNameJson(ReadOnlySpan<byte> source, Utf8JsonWriter json)
    {
        _ = source;
        json.WriteStartObject();
        json.WriteString("site_name", SyncSiteName);
        json.WriteEndObject();
    }

    /// <summary>Test stream converter that emits a fixed site_name JSON document.</summary>
    /// <param name="source">Ignored source stream.</param>
    /// <param name="json">Target JSON writer.</param>
    /// <param name="cancellationToken">Ignored cancellation token.</param>
    /// <returns>Completed task.</returns>
    private static Task WriteSiteNameJsonAsync(Stream source, Utf8JsonWriter json, CancellationToken cancellationToken)
    {
        _ = source;
        _ = cancellationToken;
        json.WriteStartObject();
        json.WriteString("site_name", AsyncSiteName);
        json.WriteEndObject();
        return Task.CompletedTask;
    }
}
