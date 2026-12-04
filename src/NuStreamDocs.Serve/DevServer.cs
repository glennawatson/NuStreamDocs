// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using NuStreamDocs.Common;

namespace NuStreamDocs.Serve;

/// <summary>
/// AOT-friendly dev server: serves the output directory as static files, exposes a
/// <c>/__livereload</c> websocket, and injects a reload script into HTML responses.
/// </summary>
internal static class DevServer
{
    /// <summary>Path of the websocket endpoint browsers connect to.</summary>
    private const string LiveReloadPath = "/__livereload";

    /// <summary>Site-rooted path served on a 404.</summary>
    private const string NotFoundPagePath = "/404.html";

    /// <summary>UTF-8 bytes for the reload script.</summary>
    private static readonly byte[] ReloadScriptBytes =
    [
        .. "<script>(function(){var s=new WebSocket((location.protocol==='https:'?'wss':'ws')+'://'+location.host+'/__livereload');"u8,
        .. "s.onmessage=function(e){if(e.data==='reload'){location.reload()}};s.onerror=function(){};})();</script>"u8,
    ];

    /// <summary>Gets the closing-body marker the injection middleware splits HTML on.</summary>
    public static ReadOnlySpan<byte> BodyCloseMarker => "</body>"u8;

    /// <summary>Gets the reload-script bytes the injection middleware splices into HTML responses.</summary>
    public static ReadOnlySpan<byte> ReloadScriptMarker => ReloadScriptBytes;

    /// <summary>Gets the reload-script bytes as a <see cref="ReadOnlyMemory{T}"/>.</summary>
    public static ReadOnlyMemory<byte> ReloadScriptMemory => ReloadScriptBytes;

    /// <summary>Builds and starts the AOT-friendly <see cref="WebApplication"/> bound to <paramref name="options"/>.</summary>
    /// <param name="outputRoot">Directory to serve as static content.</param>
    /// <param name="options">Watch + serve options.</param>
    /// <param name="broker">LiveReload connection registry.</param>
    /// <param name="cancellationToken">Cancellation token; cancellation triggers a graceful shutdown.</param>
    /// <returns>Started <see cref="WebApplication"/>.</returns>
    internal static async Task<WebApplication> StartAsync(
        string outputRoot,
        WatchAndServeOptions options,
        LiveReloadBroker broker,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(outputRoot);

        _ = Directory.CreateDirectory(outputRoot);
        var app = BuildApplication(outputRoot, options, broker);
        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        return app;
    }

    /// <summary>Builds the bind URL from <paramref name="options"/>.</summary>
    /// <param name="options">Options.</param>
    /// <returns>URL string suitable for <see cref="HostingAbstractionsWebHostBuilderExtensions.UseUrls"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static UrlPath BuildUrl(in WatchAndServeOptions options) =>
        string.Create(CultureInfo.InvariantCulture, $"http://{options.Host}:{options.Port}");

    /// <summary>Binds a literal IP address as supplied, or uses loopback for a host name.</summary>
    /// <param name="kestrel">Server endpoints to configure.</param>
    /// <param name="options">Requested host and port.</param>
    internal static void ConfigureEndpoint(KestrelServerOptions kestrel, in WatchAndServeOptions options)
    {
        if (IPAddress.TryParse(options.Host, out var ip))
        {
            kestrel.Listen(ip, options.Port);
            return;
        }

        kestrel.ListenLocalhost(options.Port);
    }

    /// <summary>Closes <paramref name="socket"/> with a 1-second timeout so a misbehaving browser can't hang shutdown.</summary>
    /// <param name="socket">Socket to close.</param>
    /// <returns>Async task.</returns>
    internal static async Task TryGracefulCloseAsync(WebSocket socket)
    {
        if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
        {
            return;
        }

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(1));
        try
        {
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "shutdown", cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            socket.Abort();
        }
        catch (WebSocketException)
        {
            socket.Abort();
        }
    }

    /// <summary>Builds the slim WebApplication without starting it.</summary>
    /// <param name="outputRoot">Static-file root.</param>
    /// <param name="options">Watch + serve options.</param>
    /// <param name="broker">LiveReload registry.</param>
    /// <returns>Configured <see cref="WebApplication"/>.</returns>
    private static WebApplication BuildApplication(
        string outputRoot,
        WatchAndServeOptions options,
        LiveReloadBroker broker)
    {
        var builder = WebApplication.CreateSlimBuilder();
        _ = builder.WebHost.ConfigureKestrel((_, kestrel) => ConfigureEndpoint(kestrel, options));
        _ = builder.Services.AddSingleton(broker);
        var app = builder.Build();
        ConfigurePipeline(app, outputRoot, options);
        return app;
    }

    /// <summary>Wires the request pipeline: websocket endpoint, optional script injection, static files.</summary>
    /// <param name="app">Application to configure.</param>
    /// <param name="outputRoot">Static root.</param>
    /// <param name="options">Watch + serve options.</param>
    private static void ConfigurePipeline(WebApplication app, string outputRoot, in WatchAndServeOptions options)
    {
        _ = app.UseWebSockets();

        // Re-execute the pipeline against /404.html when a request would otherwise 404, so the
        // configured not-found page (synthesized by ThemePluginBase or authored as 404.md) is
        // served on every missing path. The status code stays 404 — only the body is swapped.
        _ = app.UseStatusCodePagesWithReExecute(NotFoundPagePath);

        // Path-restricted MapGet avoids the manual path-check in Use().
        // When using a specialized RequestDelegate, RDG emits no reflection.
        _ = app.MapGet(LiveReloadPath, LiveReloadDispatchAsync);

        if (options.LiveReload)
        {
            _ = app.Use(HtmlInjectionMiddleware.InvokeAsync);
        }

        PhysicalFileProvider fileProvider = new(Path.GetFullPath(outputRoot));
        DefaultFilesOptions defaultFiles = new() { FileProvider = fileProvider };
        defaultFiles.DefaultFileNames.Clear();
        defaultFiles.DefaultFileNames.Add("index.html");
        _ = app.UseDefaultFiles(defaultFiles);
        _ = app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = fileProvider,
            ContentTypeProvider = new FileExtensionContentTypeProvider(),
            ServeUnknownFileTypes = true,
            DefaultContentType = "application/octet-stream",
        });
    }

    /// <summary>Routes <c>/__livereload</c> to the websocket handler; everything else falls through to static-file middleware.</summary>
    /// <param name="ctx">HTTP context.</param>
    /// <returns>Async task.</returns>
    private static async Task LiveReloadDispatchAsync(HttpContext ctx)
    {
        if (ctx.WebSockets.IsWebSocketRequest)
        {
            var broker = ctx.RequestServices.GetRequiredService<LiveReloadBroker>();
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
            await broker.TrackAsync(socket, ctx.RequestAborted).ConfigureAwait(false);
            await TryGracefulCloseAsync(socket).ConfigureAwait(false);
            return;
        }

        // An empty upgrade error must not re-execute the missing-page handler.
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        ctx.Response.ContentLength = 0;
    }
}
