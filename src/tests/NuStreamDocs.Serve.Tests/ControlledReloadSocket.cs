// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.WebSockets;
using System.Runtime.CompilerServices;

namespace NuStreamDocs.Serve.Tests;

/// <summary>A controllable WebSocket for testing reload and shutdown without a network connection.</summary>
internal sealed class ControlledReloadSocket : WebSocket
{
    /// <summary>Completes when the simulated peer sends its close frame.</summary>
    private readonly TaskCompletionSource<WebSocketReceiveResult> _peerClosing = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets or sets the current simulated socket state.</summary>
    public WebSocketState SocketState { get; set; } = WebSocketState.Open;

    /// <summary>Gets the error to return from a receive operation.</summary>
    public Exception? ReceiveFailure { get; init; }

    /// <summary>Gets the error to return from a send operation.</summary>
    public Exception? SendFailure { get; init; }

    /// <summary>Gets the error to return from a close handshake.</summary>
    public Exception? CloseFailure { get; init; }

    /// <summary>Gets whether Abort simulates a race with disposal.</summary>
    public bool DisposeDuringAbort { get; init; }

    /// <summary>Gets the number of shutdown abort requests received.</summary>
    public int AbortCalls { get; private set; }

    /// <summary>Gets the number of close handshakes requested.</summary>
    public int CloseCalls { get; private set; }

    /// <summary>Gets the last text message sent to the peer.</summary>
    public byte[] SentBytes { get; private set; } = [];

    /// <inheritdoc/>
    public override WebSocketCloseStatus? CloseStatus =>
        SocketState is WebSocketState.Closed ? WebSocketCloseStatus.NormalClosure : null;

    /// <inheritdoc/>
    public override string? CloseStatusDescription => null;

    /// <inheritdoc/>
    public override WebSocketState State => SocketState;

    /// <inheritdoc/>
    public override string? SubProtocol => null;

    /// <inheritdoc/>
    public override void Abort()
    {
        AbortCalls++;
        SocketState = WebSocketState.Aborted;
        CloseFromPeer();
        ObjectDisposedException.ThrowIf(DisposeDuringAbort, this);
    }

    /// <inheritdoc/>
    public override Task CloseAsync(
        WebSocketCloseStatus closeStatus,
        string? statusDescription,
        CancellationToken cancellationToken)
    {
        CloseCalls++;
        cancellationToken.ThrowIfCancellationRequested();
        if (CloseFailure is { } failure)
        {
            return Task.FromException(failure);
        }

        SocketState = WebSocketState.Closed;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override Task CloseOutputAsync(
        WebSocketCloseStatus closeStatus,
        string? statusDescription,
        CancellationToken cancellationToken) =>
        CloseAsync(closeStatus, statusDescription, cancellationToken);

    /// <inheritdoc/>
    public override void Dispose()
    {
        CloseFromPeer();
        SocketState = WebSocketState.Closed;
    }

    /// <inheritdoc/>
    public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) =>
        ReceiveFailure is { } failure ? Task.FromException<WebSocketReceiveResult>(failure) : _peerClosing.Task.WaitAsync(cancellationToken);

    /// <inheritdoc/>
    public override Task SendAsync(
        ArraySegment<byte> buffer,
        WebSocketMessageType messageType,
        bool endOfMessage,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (SendFailure is { } failure)
        {
            return Task.FromException(failure);
        }

        SentBytes = buffer.AsSpan().ToArray();
        return Task.CompletedTask;
    }

    /// <summary>Sends a close frame from the peer to the process receiving the next frame.</summary>
    internal void CloseFromPeer() =>
        _ = _peerClosing.TrySetResult(new(0, WebSocketMessageType.Close, true));
}
