using System.Text.Json;
using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Mocks WebSockets that the page opens. See <see cref="RouteWebSocketAsync(string, Action{WebSocketRoute}, CancellationToken)"/>.</summary>
public sealed partial class Page
{
    private const string SocketBinding = "__webwrightSocket";

    // Guarded by _socketRoutes.
    private readonly List<SocketRoute> _socketRoutes = new();
    private readonly Dictionary<string, WebSocketRoute> _openSockets = new();
    private Task? _socketMock;

    private sealed record SocketRoute(string Id, Action<WebSocketRoute> Handler);

    /// <summary>
    /// Mocks WebSockets opened by this page whose URL matches the glob. <paramref name="handler"/> runs for each new
    /// connection and can answer it with <see cref="WebSocketRoute.Send(string)"/>; it does not reach a real server.
    /// Routes apply to documents that load after they are set, so set them before navigating.
    /// </summary>
    public Task RouteWebSocketAsync(string urlGlob, Action<WebSocketRoute> handler, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(urlGlob);
        return AddSocketRouteAsync(UrlMatcher.GlobToRegex(Context.ResolveGlob(urlGlob)), handler, cancellationToken);
    }

    /// <inheritdoc cref="RouteWebSocketAsync(string, Action{WebSocketRoute}, CancellationToken)"/>
    public Task RouteWebSocketAsync(Regex url, Action<WebSocketRoute> handler, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        return AddSocketRouteAsync(url, handler, cancellationToken);
    }

    private async Task AddSocketRouteAsync(Regex pattern, Action<WebSocketRoute> handler, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (IsClosed)
        {
            throw new TargetClosedException("Cannot add a WebSocket route: the page is closed.");
        }

        var js = JsRegex.From(pattern);
        var id = Guid.NewGuid().ToString("N");
        Task install;
        lock (_socketRoutes)
        {
            _socketMock ??= InstallSocketMockAsync();
            install = _socketMock;
            _socketRoutes.Add(new SocketRoute(id, handler));
        }

        await install.WaitAsync(cancellationToken).ConfigureAwait(false);
        var add = "(() => { window.__webwrightSockets.addRoute("
            + $"{JsonSerializer.Serialize(id)}, {JsonSerializer.Serialize(js.Source)}, {JsonSerializer.Serialize(js.Flags)}); return true; }})()";
        await AddInitScriptAsync(add, cancellationToken).ConfigureAwait(false);
        await MainFrame.EvaluateAsync<bool?>(add, cancellationToken).ConfigureAwait(false);
    }

    // Installs the WebSocket replacement in every document this page loads from now on, and in the current main document.
    private async Task InstallSocketMockAsync()
    {
        await AddInitScriptAsync(SocketMockScript).ConfigureAwait(false);
        if (!HasBinding(SocketBinding))
        {
            await ExposeBindingAsync(SocketBinding, new Func<BindingSource, string, Task>(OnSocketMessageAsync)).ConfigureAwait(false);
        }

        await MainFrame.EvaluateAsync<bool?>(SocketMockScript).ConfigureAwait(false);
    }

    private Task OnSocketMessageAsync(BindingSource source, string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var message = document.RootElement;
        var id = message.GetProperty("id").GetString()!;
        switch (message.GetProperty("type").GetString())
        {
            case "open":
                OpenRoutedSocket(source.Frame, id, message.GetProperty("route").GetString()!, message.GetProperty("url").GetString()!);
                break;

            case "send":
                if (FindOpenSocket(id) is { } sent)
                {
                    var binary = message.GetProperty("binary").GetBoolean();
                    var data = message.GetProperty("data").GetString()!;
                    sent.ReceivedFromPage(binary
                        ? new WebSocketFrame(Sent: true, Text: null, Binary: Convert.FromBase64String(data))
                        : new WebSocketFrame(Sent: true, Text: data, Binary: null));
                }

                break;

            case "close":
                if (TakeOpenSocket(id) is { } closed)
                {
                    closed.ClosedByPage();
                }

                break;
        }

        return Task.CompletedTask;
    }

    private void OpenRoutedSocket(Frame frame, string id, string routeId, string url)
    {
        Action<WebSocketRoute>? handler;
        lock (_socketRoutes)
        {
            handler = _socketRoutes.LastOrDefault(r => r.Id == routeId)?.Handler;
        }

        if (handler is null)
        {
            return;
        }

        var socket = new WebSocketRoute(frame, id, url);
        lock (_socketRoutes)
        {
            _openSockets[id] = socket;
        }

        // The page learns that the socket is open before the handler can send anything.
        socket.Opened();
        try
        {
            handler(socket);
        }
        catch (Exception)
        {
            // A handler that throws closes the socket, as a server that fails would.
            socket.Close(1011, "The route handler failed.");
        }
    }

    private WebSocketRoute? FindOpenSocket(string id)
    {
        lock (_socketRoutes)
        {
            return _openSockets.GetValueOrDefault(id);
        }
    }

    private WebSocketRoute? TakeOpenSocket(string id)
    {
        lock (_socketRoutes)
        {
            if (_openSockets.Remove(id, out var socket))
            {
                return socket;
            }

            return null;
        }
    }

    /// <summary>
    /// Replaces <c>window.WebSocket</c>. A socket whose URL matches a route is answered by the route; any other socket
    /// is an ordinary one. Routes are kept in <c>__webwrightSockets.routes</c>, newest last.
    /// </summary>
    private const string SocketMockScript = """
(() => {
  if (window.__webwrightSockets) return true;
  const Native = window.WebSocket;
  const documentId = Math.random().toString(36).slice(2);
  let counter = 0;
  const routes = [];
  const live = new Map();
  const notify = (payload) => {
    try {
      const reply = window.__webwrightSocket(JSON.stringify(payload));
      if (reply && typeof reply.catch === 'function') reply.catch(() => {});
    } catch (error) {
      // The binding is not there, so there is nobody to tell.
    }
  };
  const fire = (socket, type, init) => {
    const event = type === 'message' ? new MessageEvent('message', init)
      : type === 'close' ? new CloseEvent('close', init) : new Event(type);
    socket.dispatchEvent(event);
    const handler = socket['on' + type];
    if (typeof handler === 'function') handler.call(socket, event);
  };
  const toBase64 = (bytes) => {
    let text = '';
    for (let i = 0; i < bytes.length; i++) text += String.fromCharCode(bytes[i]);
    return btoa(text);
  };
  const fromBase64 = (text) => {
    const binary = atob(text);
    const bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
    return bytes.buffer;
  };

  class MockWebSocket extends EventTarget {
    constructor(url, protocols) {
      super();
      const absolute = new URL(String(url), location.href).href;
      const route = routes.slice().reverse().find((r) => r.pattern.test(absolute));
      if (!route) return new Native(url, protocols);
      this.url = absolute;
      this.readyState = 0;
      this.protocol = '';
      this.extensions = '';
      this.bufferedAmount = 0;
      this.binaryType = 'blob';
      this.onopen = null;
      this.onmessage = null;
      this.onclose = null;
      this.onerror = null;
      this.id = documentId + ':' + (++counter);
      live.set(this.id, this);
      notify({ type: 'open', id: this.id, route: route.id, url: absolute });
    }

    send(data) {
      if (this.readyState === 0) throw new DOMException('WebSocket is still in CONNECTING state', 'InvalidStateError');
      if (this.readyState !== 1) return;
      if (typeof data === 'string') {
        notify({ type: 'send', id: this.id, binary: false, data });
      } else if (data instanceof ArrayBuffer) {
        notify({ type: 'send', id: this.id, binary: true, data: toBase64(new Uint8Array(data)) });
      } else if (ArrayBuffer.isView(data)) {
        notify({ type: 'send', id: this.id, binary: true, data: toBase64(new Uint8Array(data.buffer, data.byteOffset, data.byteLength)) });
      } else {
        throw new TypeError('A mocked WebSocket sends strings, ArrayBuffers and typed arrays');
      }
    }

    close(code, reason) {
      if (this.readyState >= 2) return;
      this.readyState = 2;
      notify({ type: 'close', id: this.id, code: code ?? 1000, reason: reason ?? '' });
      this.readyState = 3;
      live.delete(this.id);
      fire(this, 'close', { code: code ?? 1000, reason: reason ?? '', wasClean: true });
    }
  }

  window.__webwrightSockets = {
    routes,
    addRoute(id, source, flags) {
      routes.push({ id, pattern: new RegExp(source, flags) });
    },
    // Called by the server side: open, message (data: { binary, data }) or close (data: { code, reason }).
    deliver(id, type, data) {
      const socket = live.get(id);
      if (!socket) return false;
      if (type === 'open') {
        socket.readyState = 1;
        fire(socket, 'open');
      } else if (type === 'message') {
        fire(socket, 'message', { data: data.binary ? fromBase64(data.data) : data.data });
      } else if (type === 'close') {
        socket.readyState = 3;
        live.delete(id);
        fire(socket, 'close', { code: data.code, reason: data.reason, wasClean: true });
      }
      return true;
    },
  };
  window.WebSocket = MockWebSocket;
  return true;
})()
""";
}
