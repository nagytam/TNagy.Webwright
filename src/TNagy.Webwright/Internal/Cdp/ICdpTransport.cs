namespace TNagy.Webwright.Internal.Cdp;

/// <summary>
/// A bidirectional channel carrying text frames of Chrome DevTools Protocol JSON.
/// The real implementation is a WebSocket; tests use an in-memory implementation.
/// </summary>
internal interface ICdpTransport : IAsyncDisposable
{
    Task SendAsync(string message, CancellationToken cancellationToken);

    /// <summary>Returns the next complete message, or <c>null</c> once the connection has closed.</summary>
    Task<string?> ReceiveAsync(CancellationToken cancellationToken);
}
