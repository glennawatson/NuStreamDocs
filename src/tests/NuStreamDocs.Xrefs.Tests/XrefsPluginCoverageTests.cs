// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using NuStreamDocs.Autorefs;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Xrefs.Tests;

/// <summary>Tests xref registration, default priorities, and import transport boundaries.</summary>
public class XrefsPluginCoverageTests
{
    /// <summary>One-arg ctor with a shared registry sets Registry.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RegistryCtor()
    {
        AutorefsRegistry registry = new();
        XrefsPlugin plugin = new(registry);
        await Assert.That(plugin.Registry).IsEqualTo(registry);
    }

    /// <summary>The default plugin schedules normally and needs no configuration imports.</summary>
    /// <param name="cancellationToken">Token that cancels configuration.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ConfigureAsync_DefaultOptions_LeavesRegistryEmpty(CancellationToken cancellationToken)
    {
        using var temp = TempDir.Create();
        var plugin = new XrefsPlugin();

        await plugin.ConfigureAsync(new(temp.Root, temp.Root, [], new()), cancellationToken);

        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.FinalizePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.Registry.Count).IsEqualTo(0);
    }

    /// <summary>Canceled HTTP imports and unsupported sources leave the registry untouched.</summary>
    /// <param name="source">Source that must not produce a registered xref.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("http://127.0.0.1:1/xrefmap.json")]
    [Arguments("https://127.0.0.1:1/xrefmap.json")]
    [Arguments("ftp://127.0.0.1:1/xrefmap.json")]
    [Arguments("missing-relative-xrefmap.json")]
    public async Task ConfigureAsync_CanceledOrUnsupportedImport_RegistersNothing(string source)
    {
        using var temp = TempDir.Create();
        var options = XrefsOptions.Default with { Imports = [new(source)] };
        var plugin = new XrefsPlugin(new AutorefsRegistry(), options);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await plugin.ConfigureAsync(new(temp.Root, temp.Root, [], new()), cancellation.Token);

        await Assert.That(plugin.Registry.Count).IsEqualTo(0);
    }

    /// <summary>Receives successful response bytes and treats HTTP status failures as missing imports.</summary>
    /// <param name="status">Status returned by the offline message handler.</param>
    /// <param name="cancellationToken">Token that cancels the request.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(HttpStatusCode.OK)]
    [Arguments(HttpStatusCode.NotFound)]
    public async Task ReadImportBytesAsync_HttpResponse_HandlesSuccessAndFailure(HttpStatusCode status, CancellationToken cancellationToken)
    {
        using var fixture = new FixtureTransport(status);

        var bytes = await XrefsPlugin.ReadImportBytesAsync("https://xref.example.test/map.json", fixture.Client, cancellationToken);

        if (status is HttpStatusCode.OK)
        {
            await Assert.That(bytes.AsSpan().SequenceEqual("{}"u8)).IsTrue();
            return;
        }

        await Assert.That(bytes).IsEmpty();
    }

    /// <summary>Owns the client and handler for one offline transport fixture.</summary>
    /// <param name="status">Status returned by the fixture.</param>
    private sealed class FixtureTransport(HttpStatusCode status) : IDisposable
    {
        /// <summary>Gets the client that routes requests to the fixture.</summary>
        public HttpClient Client { get; } = new(new FixtureHandler(status));

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose() => Client.Dispose();
    }

    /// <summary>Returns a synthetic HTTP response without a live connection.</summary>
    /// <param name="status">HTTP status to send back.</param>
    private sealed class FixtureHandler(HttpStatusCode status) : HttpMessageHandler
    {
        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent([.. "{}"u8]) });
    }
}
