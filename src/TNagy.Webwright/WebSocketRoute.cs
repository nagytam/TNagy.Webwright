using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>
/// A WebSocket that a page opened while a route matched it. The page talks to this object instead of a server:
/// messages the page sends arrive in <see cref="OnMessage"/>, and <see cref="Send"/> delivers messages to the page.
/// Set a route with <see cref="Page.RouteWebSocketAsync(string, Action{WebSocketRoute}, CancellationToken)"/>.
/// </summary>
/// <remarks>
/// Routes apply to documents that load after they are set, and to the page's current main document. A WebSocket
/// that the page opened before its route was set is not affected. Mocked sockets do not raise the page's
/// <see cref="Page.WebSocket"/> event.
/// </remarks>
public sealed class WebSocketRoute
{
    private readonly Frame _frame;
    private readonly string _socketId;
    private readonly object _sync = new();
    private Task _delivery = Task.CompletedTask;
    private Action<WebSocketFrame>? _onMessage;
    // Messages the page sends before a handler is set wait here, so none is lost to that race.
    private readonly Queue<WebSocketFrame> _pendingFromPage = new();
    private Action? _onClose;

    internal WebSocketRoute(Frame frame, string socketId, string url)
    {
        _frame = frame;
        _socketId = socketId;
        Url = url;
    }

    /// <summary>The URL the page connected to.</summary>
    public string Url { get; }

    /// <summary>
    /// Calls <paramref name="handler"/> with every message the page sends. A text message has <see cref="WebSocketFrame.Text"/>,
    /// a binary one <see cref="WebSocketFrame.Binary"/>. Setting it again replaces the handler.
    /// </summary>
    public void OnMessage(Action<WebSocketFrame> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        List<WebSocketFrame> pending;
        lock (_sync)
        {
            _onMessage = handler;
            pending = new List<WebSocketFrame>(_pendingFromPage);
            _pendingFromPage.Clear();
        }

        foreach (var frame in pending)
        {
            handler(frame);
        }
    }

    /// <summary>Calls <paramref name="handler"/> when the page closes the WebSocket.</summary>
    public void OnClose(Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_sync)
        {
            _onClose = handler;
        }
    }

    /// <summary>Sends a text message to the page. Messages reach the page in the order they are sent.</summary>
    public void Send(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Post("message", new { binary = false, data = text });
    }

    /// <summary>Sends a binary message to the page.</summary>
    public void SendBinary(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Post("message", new { binary = true, data = Convert.ToBase64String(data) });
    }

    /// <summary>Closes the WebSocket from the server side, with a close code and reason.</summary>
    public void Close(int code = 1000, string reason = "") => Post("close", new { code, reason });

    internal void Opened() => Post("open", null);

    internal void ReceivedFromPage(WebSocketFrame frame)
    {
        Action<WebSocketFrame>? handler;
        lock (_sync)
        {
            handler = _onMessage;
            if (handler is null)
            {
                _pendingFromPage.Enqueue(frame);
                return;
            }
        }

        handler(frame);
    }

    internal void ClosedByPage()
    {
        Action? handler;
        lock (_sync)
        {
            handler = _onClose;
        }

        handler?.Invoke();
    }

    // Deliveries run one after another, so that the page sees them in the order they were made.
    private void Post(string type, object? data)
    {
        lock (_sync)
        {
            _delivery = _delivery.ContinueWith(_ => DeliverAsync(type, data), TaskScheduler.Default).Unwrap();
        }
    }

    private async Task DeliverAsync(string type, object? data)
    {
        var expression = "window.__webwrightSockets && window.__webwrightSockets.deliver("
            + $"{JsonSerializer.Serialize(_socketId)}, {JsonSerializer.Serialize(type)}, {JsonSerializer.Serialize(data)})";
        try
        {
            await _frame.EvaluateAsync<bool?>(expression).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebwrightException or CdpException)
        {
            // The page or frame has gone: there is nothing left to deliver to.
        }
    }
}
