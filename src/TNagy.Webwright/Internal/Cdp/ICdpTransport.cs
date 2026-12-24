namespace TNagy.Webwright.Internal.Cdp;

/// <summary>
/// A bidirectional channel carrying text frames of Chrome DevTools Protocol JSON.
/// The real implementation is a WebSocket; tests use an in-memory implementation.
/// </summary>
internal interface ICdpTransport : IAsyncDisposable
{
    /// <summary>
    /// Sends one message, encoded as UTF-8. The token cancels waiting for a turn to send; a message that has been
    /// started is always sent whole.
    /// </summary>
    Task SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the next complete message as UTF-8, or <c>null</c> once the connection has closed. The memory is only
    /// valid until the next call.
    /// </summary>
    ValueTask<ReadOnlyMemory<byte>?> ReceiveAsync(CancellationToken cancellationToken);
}
