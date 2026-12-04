// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;

namespace NuStreamDocs.Serve.Tests;

/// <summary>End-to-end HTTP tests against the dev server's request pipeline.</summary>
/// <remarks>
/// Each test stands up a real Kestrel server bound to an ephemeral loopback port, drives a
/// real <see cref="HttpClient"/> at it, and tears the host down on dispose. The dev server is
/// AOT-shaped so we can't use <c>WebApplicationFactory</c>'s in-memory transport — but a
/// loopback Kestrel is cheap enough that the per-test overhead is fine for a handful of
/// scenarios.
/// </remarks>
public class DevServerTests
{
    /// <summary>Index request path.</summary>
    private const string IndexRequestPath = "/index.html";

    /// <summary>Ip host port.</summary>
    private const int IpHostPort = 9100;

    /// <summary>Dns host port.</summary>
    private const int DnsHostPort = 1234;

    /// <summary>Index file name.</summary>
    private const string IndexFileName = "index.html";

    /// <summary>Path used by both HTTP and WebSocket live-reload requests.</summary>
    private const string LiveReloadPath = "/__livereload";

    /// <summary>Maximum duration of the WebSocket exchange.</summary>
    private const int ExchangeTimeoutSeconds = 5;

    /// <summary>Poll interval for server-side WebSocket registration.</summary>
    private const int RegistrationPollMilliseconds = 10;

    /// <summary>Gets the message that tells connected browsers to reload.</summary>
    private static ReadOnlySpan<byte> ReloadPayload => "reload"u8;

    /// <summary>Requests for missing paths return the synthesised 404.html body with a 404 status.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NotFoundFallsBackTo404HtmlWithNotFoundStatus()
    {
        await using var fixture = await DevServerFixture.StartAsync(SeedHomeAndNotFound);

        using var response = await fixture.Client.GetAsync(new Uri("/does-not-exist", UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(body).Contains("Page not found");
    }

    /// <summary>Existing static files are served verbatim with a 200 status.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExistingFileServedWith200()
    {
        await using var fixture = await DevServerFixture.StartAsync(SeedHomeOnly);

        using var response = await fixture.Client.GetAsync(new Uri(IndexRequestPath, UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(body).Contains("Home");
    }

    /// <summary>The default-files middleware serves <c>index.html</c> for the directory root.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DirectoryRootServesIndexHtml()
    {
        await using var fixture = await DevServerFixture.StartAsync(SeedRootMarker);

        using var response = await fixture.Client.GetAsync(new Uri("/", UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(body).Contains("ROOT_INDEX_MARKER");
    }

    /// <summary>With LiveReload disabled, HTML responses are not augmented with the reload script.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LiveReloadDisabledSkipsScriptInjection()
    {
        await using var fixture = await DevServerFixture.StartAsync(SeedHelloBody, false);

        using var response = await fixture.Client.GetAsync(new Uri(IndexRequestPath, UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        await Assert.That(body).DoesNotContain("__livereload");
    }

    /// <summary>With LiveReload enabled, HTML responses get the reload <c>&lt;script&gt;</c> spliced in before <c>&lt;/body&gt;</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LiveReloadInjectsScript()
    {
        await using var fixture = await DevServerFixture.StartAsync(SeedHelloBody);

        using var response = await fixture.Client.GetAsync(new Uri(IndexRequestPath, UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        await Assert.That(body).Contains("__livereload");
    }

    /// <summary>Rejects a plain HTTP request to the WebSocket-only endpoint.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task LiveReloadRejectsRequestsWithoutUpgrade(CancellationToken cancellationToken)
    {
        await using var fixture = await DevServerFixture.StartAsync(SeedHomeOnly);
        using var response = await fixture.Client.GetAsync(new Uri(LiveReloadPath, UriKind.Relative), cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
    }

    /// <summary>Signals a connected browser and acknowledges its closing frame.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task LiveReloadSendsSignalAndClosesGracefully(CancellationToken cancellationToken)
    {
        await using var fixture = await DevServerFixture.StartAsync(SeedHomeOnly);
        using var browser = new ClientWebSocket();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(ExchangeTimeoutSeconds));
        var token = timeout.Token;
        var broker = fixture.App.Services.GetRequiredService<LiveReloadBroker>();
        var baseAddress = fixture.Client.BaseAddress!;
        UriBuilder endpoint = new(baseAddress) { Scheme = "ws", Path = LiveReloadPath };
        await browser.ConnectAsync(endpoint.Uri, token);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(RegistrationPollMilliseconds));
        while (broker.ConnectedCount is 0)
        {
            _ = await timer.WaitForNextTickAsync(token);
        }

        var buffer = new byte[ReloadPayload.Length];
        await browser.SendAsync(ReadOnlyMemory<byte>.Empty, WebSocketMessageType.Text, true, token);
        await Assert.That(await broker.ReloadAllAsync()).IsEqualTo(1);
        var result = await browser.ReceiveAsync(buffer.AsMemory(), token);

        await Assert.That(result.MessageType).IsEqualTo(WebSocketMessageType.Text);
        await Assert.That(result.EndOfMessage).IsTrue();
        await Assert.That(buffer.AsSpan(0, result.Count).SequenceEqual(ReloadPayload)).IsTrue();
        await browser.CloseAsync(WebSocketCloseStatus.NormalClosure, string.Empty, token);

        await Assert.That(browser.State).IsEqualTo(WebSocketState.Closed);
        await Assert.That(broker.ConnectedCount).IsEqualTo(0);
        await Assert.That(await broker.ReloadAllAsync()).IsEqualTo(0);
    }

    /// <summary><see cref="DevServer.BuildUrl"/> renders <c>http://host:port</c> for both IP and DNS hosts.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildUrlFormatsHostAndPort()
    {
        var url1 = DevServer.BuildUrl(new() { Host = "127.0.0.1", Port = IpHostPort });
        var url2 = DevServer.BuildUrl(new() { Host = "localhost", Port = DnsHostPort });
        await Assert.That(url1.Value).IsEqualTo("http://127.0.0.1:9100");
        await Assert.That(url2.Value).IsEqualTo("http://localhost:1234");
    }

    /// <summary>A host name binds a local endpoint without resolving or listening on a public address.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ConfigureEndpoint_UsesLoopbackForLocalhost()
    {
        KestrelServerOptions kestrel = new();
        IPEndPoint? bound = null;
        kestrel.ConfigureEndpointDefaults(endpoint => bound = endpoint.IPEndPoint);

        DevServer.ConfigureEndpoint(kestrel, new() { Host = "localhost", Port = DnsHostPort });

        await Assert.That(bound).IsEqualTo(new(IPAddress.Loopback, DnsHostPort));
    }

    /// <summary>Only an open socket or a received close frame needs a server handshake.</summary>
    /// <param name="state">State of the WebSocket.</param>
    /// <param name="shouldClose">Whether a close handshake is needed.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(WebSocketState.Open, true)]
    [Arguments(WebSocketState.CloseReceived, true)]
    [Arguments(WebSocketState.Closed, false)]
    public async Task TryGracefulCloseAsync_OnlyClosesActiveConnections(WebSocketState state, bool shouldClose)
    {
        using ControlledReloadSocket socket = new() { SocketState = state };
        await DevServer.TryGracefulCloseAsync(socket);
        await Assert.That(socket.CloseCalls).IsEqualTo(shouldClose ? 1 : 0);
        await Assert.That(socket.AbortCalls).IsEqualTo(0);
        await Assert.That(socket.State).IsEqualTo(WebSocketState.Closed);
    }

    /// <summary>A close timeout or transport failure aborts the socket instead of hanging shutdown.</summary>
    /// <param name="timeout">Whether the close failed because its deadline elapsed.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task TryGracefulCloseAsync_AbortsAnUnresponsiveConnection(bool timeout)
    {
        using ControlledReloadSocket socket = new() { CloseFailure = timeout ? new OperationCanceledException() : new WebSocketException() };
        await DevServer.TryGracefulCloseAsync(socket);
        await Assert.That(socket.CloseCalls).IsEqualTo(1);
        await Assert.That(socket.AbortCalls).IsEqualTo(1);
        await Assert.That(socket.State).IsEqualTo(WebSocketState.Aborted);
    }

    /// <summary><see cref="DevServer.StartAsync"/> rejects null/empty roots and a null broker.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StartAsyncValidatesArguments()
    {
        await Assert.That(StartWithEmptyRoot).Throws<ArgumentException>();
        await Assert.That(StartWithNullBroker).Throws<ArgumentNullException>();
    }

    /// <summary>The public marker spans + the memory overload all surface the same bytes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PublicMarkersAreConsistent()
    {
        await Assert.That(DevServer.BodyCloseMarker.SequenceEqual("</body>"u8)).IsTrue();
        await Assert.That(DevServer.ReloadScriptMarker.Length).IsGreaterThan(0);
        await Assert.That(DevServer.ReloadScriptMemory.Span.SequenceEqual(DevServer.ReloadScriptMarker)).IsTrue();
    }

    /// <summary>Throws <see cref="ArgumentException"/> for the empty-output-root case in <see cref="StartAsyncValidatesArguments"/>.</summary>
    /// <returns>Async task.</returns>
    private static async Task StartWithEmptyRoot() =>
        await DevServer.StartAsync(string.Empty, default, new(), CancellationToken.None).ConfigureAwait(false);

    /// <summary>Throws <see cref="ArgumentNullException"/> for the null-broker case in <see cref="StartAsyncValidatesArguments"/>.</summary>
    /// <returns>Async task.</returns>
    private static async Task StartWithNullBroker() =>
        await DevServer.StartAsync("/tmp", default, null!, CancellationToken.None).ConfigureAwait(false);

    /// <summary>Seeds the temp root with an <c>index.html</c> and a <c>404.html</c>.</summary>
    /// <param name="dir">Output root.</param>
    private static void SeedHomeAndNotFound(string dir)
    {
        File.WriteAllText(Path.Combine(dir, IndexFileName), "<!doctype html><title>Home</title>");
        File.WriteAllText(
            Path.Combine(dir, "404.html"),
            "<!doctype html><title>Missing</title><h1>Page not found</h1>");
    }

    /// <summary>Seeds the temp root with a single <c>index.html</c>.</summary>
    /// <param name="dir">Output root.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SeedHomeOnly(string dir) =>
        File.WriteAllText(Path.Combine(dir, IndexFileName), "<!doctype html><title>Home</title>");

    /// <summary>Seeds the temp root with a recognisable index marker.</summary>
    /// <param name="dir">Output root.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SeedRootMarker(string dir) =>
        File.WriteAllText(Path.Combine(dir, IndexFileName), "<!doctype html>ROOT_INDEX_MARKER");

    /// <summary>Seeds the temp root with a body-bearing HTML page used by injection tests.</summary>
    /// <param name="dir">Output root.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SeedHelloBody(string dir) =>
        File.WriteAllText(Path.Combine(dir, IndexFileName), "<!doctype html><body>hello</body></html>");

    /// <summary>Disposable test fixture: starts a real Kestrel-backed dev server on an ephemeral port.</summary>
    private sealed class DevServerFixture : IAsyncDisposable
    {
        /// <summary>Maximum wait for the server to stop during teardown.</summary>
        private const int ShutdownTimeoutSeconds = 2;

        /// <summary>Initializes a new instance of the <see cref="DevServerFixture"/> class.</summary>
        /// <param name="root">Temp directory used as the static root.</param>
        /// <param name="app">Started <see cref="Microsoft.AspNetCore.Builder.WebApplication"/>.</param>
        /// <param name="client">HTTP client wired to the chosen port.</param>
        private DevServerFixture(string root, WebApplication app, HttpClient client)
        {
            Root = root;
            App = app;
            Client = client;
        }

        /// <summary>Gets the temp output root.</summary>
        public string Root { get; }

        /// <summary>Gets the underlying web application.</summary>
        public WebApplication App { get; }

        /// <summary>Gets the HTTP client wired to the dev server's base address.</summary>
        public HttpClient Client { get; }

        /// <summary>Starts the server, populates the static root via <paramref name="seed"/>, and yields a fixture.</summary>
        /// <param name="seed">Callback invoked with the absolute root path to populate fixture content.</param>
        /// <param name="liveReload">When true (default) the live-reload middleware is wired in.</param>
        /// <returns>The fixture.</returns>
        public static async Task<DevServerFixture> StartAsync(Action<string> seed, bool liveReload = true)
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                $"smkd-devserver-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
            _ = Directory.CreateDirectory(root);
            seed(root);

            WatchAndServeOptions options = new() { Host = "127.0.0.1", Port = 0, LiveReload = liveReload };

            var app = await DevServer.StartAsync(root, options, new(), CancellationToken.None).ConfigureAwait(false);
            var boundAddress = GetFirstBoundAddress(app);
            var baseUri = boundAddress.EndsWith('/') ? boundAddress : $"{boundAddress}/";
            HttpClient client = new() { BaseAddress = new(baseUri, UriKind.Absolute) };
            return new(root, app, client);
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            try
            {
                using CancellationTokenSource stopCts = new(TimeSpan.FromSeconds(ShutdownTimeoutSeconds));
                await App.StopAsync(stopCts.Token).ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    await App.DisposeAsync().ConfigureAwait(false);
                }
                finally
                {
                    TryDeleteDirectory(Root);
                }
            }
        }

        /// <summary>Reads the first Kestrel bound address after startup without LINQ allocations.</summary>
        /// <param name="app">Started web application.</param>
        /// <returns>Bound HTTP URL.</returns>
        /// <exception cref="InvalidOperationException">Thrown when Kestrel reports no bound addresses.</exception>
        private static string GetFirstBoundAddress(WebApplication app)
        {
            var addresses = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!
                .Addresses;
            using var enumerator = addresses.GetEnumerator();
            if (enumerator.MoveNext())
            {
                return enumerator.Current;
            }

            throw new InvalidOperationException("Kestrel reported no bound addresses.");
        }

        /// <summary>Deletes <paramref name="path"/> best-effort when OS file watchers release handles asynchronously.</summary>
        /// <param name="path">Directory path.</param>
        private static void TryDeleteDirectory(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            try
            {
                Directory.Delete(path, true);
            }
            catch (IOException)
            {
                // PhysicalFileProvider watcher handle may release asynchronously on Windows.
            }
            catch (UnauthorizedAccessException)
            {
                // Same transient handle release race on Windows.
            }
        }
    }
}
