using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace TNagy.Webwright.Tests.Infrastructure;

/// <summary>
/// A tiny HTTP proxy on localhost that answers every plain HTTP request itself, so that host names that do not exist
/// can be "reached" without any network. With a user name set it demands Basic authentication.
/// </summary>
public sealed class ProxyTestServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly string? _expected;

    public ProxyTestServer(string? username = null, string? password = null)
    {
        _expected = username is null ? null : "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}"));
        _listener.Start();
        _ = Task.Run(AcceptAsync);
    }

    public string Server => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    /// <summary>The absolute URLs of the requests that were let through.</summary>
    public ConcurrentQueue<string> Served { get; } = new();

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = Task.Run(() => RespondAsync(client));
            }
            catch (Exception)
            {
                return;
            }
        }
    }

    private async Task RespondAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                var buffer = new byte[16 * 1024];
                var read = await stream.ReadAsync(buffer, _stop.Token);
                var lines = Encoding.ASCII.GetString(buffer, 0, read).Split("\r\n");
                var request = lines[0].Split(' ');
                if (request.Length < 2 || !request[1].StartsWith("http://", StringComparison.Ordinal))
                {
                    await WriteAsync(stream, "502 Bad Gateway", string.Empty, "");
                    return;
                }

                const string header = "Proxy-Authorization:";
                var sent = lines.FirstOrDefault(l => l.StartsWith(header, StringComparison.OrdinalIgnoreCase));
                if (_expected is not null && sent?[header.Length..].Trim() != _expected)
                {
                    await WriteAsync(stream, "407 Proxy Authentication Required", "Proxy-Authenticate: Basic realm=\"proxy\"\r\n", "denied");
                    return;
                }

                Served.Enqueue(request[1]);
                await WriteAsync(stream, "200 OK", string.Empty, "<title>proxied</title><p id=p>through the proxy</p>");
            }
        }
        catch (Exception)
        {
            // The client gave up.
        }
    }

    private async Task WriteAsync(NetworkStream stream, string status, string headers, string body)
    {
        var response = $"HTTP/1.1 {status}\r\n{headers}Content-Type: text/html\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
        await stream.WriteAsync(Encoding.UTF8.GetBytes(response), _stop.Token);
    }

    public ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        return ValueTask.CompletedTask;
    }
}
