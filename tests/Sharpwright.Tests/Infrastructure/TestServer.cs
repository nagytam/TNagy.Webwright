using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Sharpwright.Tests.Infrastructure;

/// <summary>A tiny HTTP server on localhost that serves registered routes. Used so pages have a real origin (cookies, navigation).</summary>
public sealed class TestServer : IAsyncDisposable
{
    private readonly HttpListener _listener;
    private readonly ConcurrentDictionary<string, RouteResponse> _routes = new();
    private readonly ConcurrentQueue<RequestRecord> _requests = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    private TestServer(int port)
    {
        Port = port;
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://localhost:{port}/");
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

    /// <summary>Registers a response for a path. Responses may set cookies via <paramref name="setCookie"/>.</summary>
    public void Route(string path, string body, string contentType = "text/html; charset=utf-8", string? setCookie = null, int status = 200) =>
        _routes[path] = new RouteResponse(body, contentType, setCookie, status);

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
        _requests.Enqueue(new RequestRecord(path, cookieHeader));

        try
        {
            if (_routes.TryGetValue(path, out var route))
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

    public sealed record RequestRecord(string Path, string CookieHeader);

    private sealed record RouteResponse(string Body, string ContentType, string? SetCookie, int Status);
}
