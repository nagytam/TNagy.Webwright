using System.Buffers;
using System.Net.WebSockets;

namespace TNagy.Webwright.Internal.Cdp;

/// <summary>WebSocket implementation of <see cref="ICdpTransport"/>.</summary>
internal sealed class WebSocketTransport : ICdpTransport
{
    private readonly ClientWebSocket _socket;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private const int InitialBuffer = 64 * 1024;
    private const int MinimumRead = 16 * 1024;
    private const int LargestRetainedBuffer = 4 * 1024 * 1024;

    private ArrayBufferWriter<byte> _message = new(InitialBuffer);

    private WebSocketTransport(ClientWebSocket socket) => _socket = socket;

    public static async Task<WebSocketTransport> ConnectAsync(
        Uri uri, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? headers = null)
    {
        var socket = new ClientWebSocket();
        foreach (var (name, value) in headers ?? HttpHeaders.Empty)
        {
            socket.Options.SetRequestHeader(name, value);
        }

        // Chrome's DevTools messages can be large (screenshots), so disable the default message size cap.
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
        try
        {
            await socket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
        return new WebSocketTransport(socket);
    }

    public async Task SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
    {
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Not cancellable: ClientWebSocket aborts the whole connection when a send is cancelled.
            await _socket.SendAsync(message, WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async ValueTask<ReadOnlyMemory<byte>?> ReceiveAsync(CancellationToken cancellationToken)
    {
        // A large message such as a screenshot must not keep its buffer alive for the rest of the connection.
        if (_message.Capacity > LargestRetainedBuffer)
        {
            _message = new ArrayBufferWriter<byte>(InitialBuffer);
        }

        _message.ResetWrittenCount();
        while (true)
        {
            var result = await _socket.ReceiveAsync(_message.GetMemory(MinimumRead), cancellationToken).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            _message.Advance(result.Count);
            if (result.EndOfMessage)
            {
                return _message.WrittenMemory;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closing", timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // The peer may already be gone; nothing useful to do.
        }
        finally
        {
            _socket.Dispose();
            _sendLock.Dispose();
        }
    }
}
