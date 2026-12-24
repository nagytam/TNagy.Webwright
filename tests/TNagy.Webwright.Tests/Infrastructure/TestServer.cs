using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Net.Sockets;
using System.Text;

namespace TNagy.Webwright.Tests.Infrastructure;

/// <summary>A tiny HTTP server on localhost that serves registered routes. Used so pages have a real origin (cookies, navigation).</summary>
public sealed class TestServer : IAsyncDisposable
{
    private readonly HttpListener _listener;
    private readonly ConcurrentDictionary<string, RouteResponse> _routes = new();
    private readonly ConcurrentQueue<RequestRecord> _requests = new();
    private readonly ConcurrentDictionary<string, Action<HttpListenerContext>> _handlers = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    private TestServer(int port)
    {
        Port = port;
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://localhost:{port}/");
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Start();
        _loop = Task.Run(ServeAsync);
    }

    public int Port { get; }

    public IReadOnlyCollection<RequestRecord> Requests => _requests.ToArray();

    public static TestServer Start()
    {
        // Find a free port, then let HttpListener bind it.
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return new TestServer(port);
    }

    /// <summary>Absolute URL for a path on this server.</summary>
    public string Url(string path = "/") => $"http://localhost:{Port}{path}";

    /// <summary>The same server under another host name, which the browser treats as a different site.</summary>
    public string CrossSiteUrl(string path = "/") => $"http://127.0.0.1:{Port}{path}";

    /// <summary>Registers a response for a path. Responses may set cookies via <paramref name="setCookie"/>.</summary>
    public void Route(string path, string body, string contentType = "text/html; charset=utf-8", string? setCookie = null, int status = 200) =>
        _routes[path] = new RouteResponse(body, contentType, setCookie, status);

    /// <summary>Writes the response of a path with code, for redirects, extra headers and delays.</summary>
    public void Handle(string path, Action<HttpListenerContext> handler) => _handlers[path] = handler;

    public void Redirect(string path, string location, int status = 302) => Handle(path, context =>
    {
        context.Response.StatusCode = status;
        context.Response.AddHeader("Location", location);
    });

    /// <summary>The WebSocket form of this server's URL for a path.</summary>
    public string WebSocketUrl(string path) => $"ws://localhost:{Port}{path}";

    // Echoes every message; "bye" closes the socket.
    private async Task EchoAsync(HttpListenerContext context)
    {
        try
        {
            var socket = (await context.AcceptWebSocketAsync(subProtocol: null)).WebSocket;
            var buffer = new byte[4096];
            while (socket.State == WebSocketState.Open)
            {
                var message = await socket.ReceiveAsync(buffer, _stop.Token);
                if (message.MessageType == WebSocketMessageType.Close
                    || Encoding.UTF8.GetString(buffer, 0, message.Count) == "bye")
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", _stop.Token);
                    return;
                }

                await socket.SendAsync(buffer.AsMemory(0, message.Count), message.MessageType, true, _stop.Token);
            }
        }
        catch (Exception)
        {
            // The browser closed the page.
        }
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                return;
            }

            _ = Task.Run(() => Respond(context));
        }
    }

    private void Respond(HttpListenerContext context)
    {
        var path = context.Request.Url?.AbsolutePath ?? "/";
        var cookieHeader = context.Request.Headers["Cookie"] ?? string.Empty;
        using var body = new MemoryStream();
        context.Request.InputStream.CopyTo(body);
        var headers = context.Request.Headers.AllKeys.ToDictionary(k => k!, k => context.Request.Headers[k]!, StringComparer.OrdinalIgnoreCase);
        _requests.Enqueue(new RequestRecord(path, cookieHeader)
        {
            Method = context.Request.HttpMethod,
            Body = Encoding.UTF8.GetString(body.ToArray()),
            Headers = headers,
            Query = context.Request.Url?.Query ?? string.Empty,
        });

        if (context.Request.IsWebSocketRequest)
        {
            _ = EchoAsync(context);
            return;
        }

        try
        {
            if (_handlers.TryGetValue(path, out var handler))
            {
                handler(context);
            }
            else if (_routes.TryGetValue(path, out var route))
            {
                context.Response.StatusCode = route.Status;
                context.Response.ContentType = route.ContentType;
                if (route.SetCookie is not null)
                {
                    context.Response.AddHeader("Set-Cookie", route.SetCookie);
                }

                var bytes = Encoding.UTF8.GetBytes(route.Body);
                context.Response.ContentLength64 = bytes.Length;
                context.Response.OutputStream.Write(bytes, 0, bytes.Length);
            }
            else
            {
                context.Response.StatusCode = 404;
            }
        }
        catch (Exception)
        {
            // The browser may have cancelled the request; ignore.
        }
        finally
        {
            try
            {
                context.Response.Close();
            }
            catch (Exception)
            {
                // Already closed.
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Close();
        return ValueTask.CompletedTask;
    }

    public sealed record RequestRecord(string Path, string CookieHeader)
    {
        public string Method { get; init; } = "GET";

        public string Body { get; init; } = string.Empty;

        public string Query { get; init; } = string.Empty;

        public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
    }

    private sealed record RouteResponse(string Body, string ContentType, string? SetCookie, int Status);
}
