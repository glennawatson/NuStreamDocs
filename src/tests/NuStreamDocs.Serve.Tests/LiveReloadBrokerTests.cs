// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.WebSockets;
using CsCheck;

namespace NuStreamDocs.Serve.Tests;

/// <summary>Tests for the <see cref="LiveReloadBroker"/>.</summary>
public class LiveReloadBrokerTests
{
    /// <summary>Disconnecting one generated subset never prevents live peers from receiving a reload.</summary>
    /// <param name="cancellationToken">Cancels socket tracking.</param>
    /// <returns>The asynchronous broker checks.</returns>
    [Test]
    public async Task GeneratedDisconnectsNotifyOnlyRemainingPeers(CancellationToken cancellationToken)
    {
        const int Samples = 32;
        const int MaximumPeers = 8;
        await Gen.Bool.Array[1, MaximumPeers].SampleAsync(
            async close =>
            {
                var broker = new LiveReloadBroker();
                var sockets = new ControlledReloadSocket[close.Length];
                var tracked = new Task[close.Length];
                var active = 0;
                try
                {
                    for (var i = 0; i < close.Length; i++)
                    {
                        var socket = new ControlledReloadSocket();
                        sockets[i] = socket;
                        tracked[i] = broker.TrackAsync(socket, cancellationToken);
                        if (close[i])
                        {
                            socket.CloseFromPeer();
                            await tracked[i];
                        }
                        else
                        {
                            active++;
                        }
                    }

                    await Assert.That(broker.ConnectedCount).IsEqualTo(active);
                    await Assert.That(await broker.ReloadAllAsync()).IsEqualTo(active);
                    for (var i = 0; i < close.Length; i++)
                    {
                        await Assert.That(sockets[i].SentBytes.AsSpan().SequenceEqual("reload"u8)).IsEqualTo(!close[i]);
                    }
                }
                finally
                {
                    foreach (var socket in sockets)
                    {
                        socket?.CloseFromPeer();
                    }

                    for (var i = 0; i < sockets.Length; i++)
                    {
                        if (sockets[i] is not { } socket)
                        {
                            continue;
                        }

                        await tracked[i];
                        socket.Dispose();
                    }
                }
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Reload broadcasts only reach tracked clients, and closing a socket unregisters it.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TrackAsync_RegistersUntilThePeerCloses(CancellationToken cancellationToken)
    {
        LiveReloadBroker broker = new();
        ControlledReloadSocket socket = new();
        var tracked = broker.TrackAsync(socket, cancellationToken);
        try
        {
            await Assert.That(broker.ConnectedCount).IsEqualTo(1);
            await Assert.That(await broker.ReloadAllAsync()).IsEqualTo(1);
            await Assert.That(socket.SentBytes.AsSpan().SequenceEqual("reload"u8)).IsTrue();
        }
        finally
        {
            socket.CloseFromPeer();
            try
            {
                await tracked;
            }
            finally
            {
                socket.Dispose();
            }
        }

        await Assert.That(broker.ConnectedCount).IsEqualTo(0);
        await Assert.That(await broker.ReloadAllAsync()).IsEqualTo(0);
    }

    /// <summary>A connection closed before registration never waits for another frame.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task TrackAsync_AlreadyClosedConnectionCompletesImmediately(CancellationToken cancellationToken)
    {
        LiveReloadBroker broker = new();
        using ControlledReloadSocket socket = new() { SocketState = WebSocketState.Closed };
        await broker.TrackAsync(socket, cancellationToken);
        await Assert.That(broker.ConnectedCount).IsEqualTo(0);
    }

    /// <summary>Closed, disposed and faulty sockets are dropped without interrupting a broadcast.</summary>
    /// <param name="failureMode">How the socket stops accepting writes.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("closed")]
    [Arguments("disposed")]
    [Arguments("transport")]
    public async Task ReloadAllAsync_DropsUnavailableClients(string failureMode, CancellationToken cancellationToken)
    {
        var sendFailure = failureMode switch
        {
            "disposed" => new ObjectDisposedException("socket"),
            "transport" => new WebSocketException(),
            _ => (Exception?)null
        };
        LiveReloadBroker broker = new();
        ControlledReloadSocket socket = new() { SendFailure = sendFailure };
        var tracked = broker.TrackAsync(socket, cancellationToken);
        try
        {
            if (sendFailure is null)
            {
                socket.SocketState = WebSocketState.Closed;
            }

            await Assert.That(await broker.ReloadAllAsync()).IsEqualTo(0);
            await Assert.That(broker.ConnectedCount).IsEqualTo(0);
        }
        finally
        {
            socket.CloseFromPeer();
            try
            {
                await tracked;
            }
            finally
            {
                socket.Dispose();
            }
        }
    }

    /// <summary>A canceled receive or transport failure ends registration without failing the server.</summary>
    /// <param name="cancelBeforeRegister">Whether the request is already canceled on entry.</param>
    /// <param name="transportFailure">Whether the pending receive faults rather than being canceled.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(false, true)]
    public async Task TrackAsync_DisconnectsOnCancellationOrTransportError(
        bool cancelBeforeRegister,
        bool transportFailure,
        CancellationToken cancellationToken)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        LiveReloadBroker broker = new();
        if (cancelBeforeRegister)
        {
            await request.CancelAsync();
        }

        ControlledReloadSocket socket = new() { ReceiveFailure = transportFailure ? new WebSocketException() : null };
        var tracked = broker.TrackAsync(socket, request.Token);
        try
        {
            await request.CancelAsync();
            await tracked;
        }
        finally
        {
            socket.Dispose();
        }

        await Assert.That(broker.ConnectedCount).IsEqualTo(0);
    }

    /// <summary>Shutdown aborts active sockets and tolerates a racing socket disposal.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AbortAll_DrainsTheRegistryEvenWhenOneSocketIsDisposed(CancellationToken cancellationToken)
    {
        LiveReloadBroker broker = new();
        ControlledReloadSocket healthy = new();
        ControlledReloadSocket disposed = new() { DisposeDuringAbort = true };
        var first = broker.TrackAsync(healthy, cancellationToken);
        var second = broker.TrackAsync(disposed, cancellationToken);
        try
        {
            broker.AbortAll();
        }
        finally
        {
            healthy.CloseFromPeer();
            disposed.CloseFromPeer();
            try
            {
                await Task.WhenAll(first, second);
            }
            finally
            {
                healthy.Dispose();
                disposed.Dispose();
            }
        }

        await Assert.That(healthy.AbortCalls).IsEqualTo(1);
        await Assert.That(disposed.AbortCalls).IsEqualTo(1);
        await Assert.That(broker.ConnectedCount).IsEqualTo(0);
    }
}
