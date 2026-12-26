using System.Text;
using System.Text.Json;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright.Internal;

/// <summary>
/// Tracks the requests and WebSockets of one page (its cross-site frames and workers included) or one service
/// worker, and hands intercepted requests to the routes. One per target, over all of its sessions.
/// </summary>
internal sealed class NetworkManager
{
    private const int Retained = 1000;

    private readonly BrowserContext _context;
    private readonly Page? _page;
    private readonly Worker? _serviceWorker;
    private readonly object _sync = new();
    private readonly Dictionary<CdpSession, Attached> _sessions = new();
    private readonly Dictionary<string, Request> _requests = new();
    private readonly Queue<string> _finished = new();
    private readonly Dictionary<string, Request> _navigations = new();
    private readonly Dictionary<string, List<(CdpSession Session, string Method, JsonElement Params)>> _early = new();
    private readonly Dictionary<string, Queue<Dictionary<string, string>>> _earlyRequestExtra = new();
    private readonly Dictionary<string, Queue<Dictionary<string, string>>> _earlyResponseExtra = new();
    private readonly Dictionary<string, TaskCompletionSource<Request>> _awaited = new();
    private readonly Dictionary<string, WebSocket> _sockets = new();
    private readonly HashSet<string> _fulfilled = new();
    private readonly HashSet<(string FetchId, bool Proxy)> _answered = new();

    public NetworkManager(BrowserContext context, Page? page, Worker? serviceWorker)
    {
        _context = context;
        _page = page;
        _serviceWorker = serviceWorker;
    }

    private double Timeout => _page?.DefaultTimeout ?? _context.DefaultTimeout;

    private bool Intercepting => _context.HasRoutes || _page?.HasRoutes == true;

    /// <summary>
    /// Starts observing a session. The commands are sent at once, without waiting for answers, so that a paused
    /// target has them in place before it is resumed. <paramref name="interceptable"/> is false for dedicated
    /// workers: their requests are intercepted on the session of the frame that owns them.
    /// </summary>
    public Task AttachAsync(CdpSession session, bool interceptable)
    {
        var attached = new Attached(interceptable);
        attached.Handler = (method, parameters) => OnEvent(session, method, parameters);
        lock (_sync)
        {
            _sessions[session] = attached;
        }

        session.EventReceived += attached.Handler;
        var enable = session.SendAsync("Network.enable", new { maxPostDataSize = 10 * 1024 * 1024 });
        return Task.WhenAll(enable, ApplyInterceptionAsync(session, attached));
    }

    public void Detach(CdpSession session)
    {
        lock (_sync)
        {
            if (_sessions.Remove(session, out var attached))
            {
                session.EventReceived -= attached.Handler;
            }
        }
    }

    /// <summary>Turns interception on or off to match whether there are routes or credentials.</summary>
    public async Task UpdateInterceptionAsync()
    {
        KeyValuePair<CdpSession, Attached>[] sessions;
        lock (_sync)
        {
            sessions = _sessions.ToArray();
        }

        foreach (var (session, attached) in sessions)
        {
            try
            {
                await ApplyInterceptionAsync(session, attached).ConfigureAwait(false);
            }
            catch (WebwrightException)
            {
                // The target went away.
            }
        }
    }

    private Task ApplyInterceptionAsync(CdpSession session, Attached attached)
    {
        if (!attached.Interceptable)
        {
            return Task.CompletedTask;
        }

        lock (_sync)
        {
            var routing = Intercepting;
            var authenticating = _context.HasCredentials;
            var wanted = (routing || authenticating, routing, authenticating);
            if (wanted == attached.Intercepting)
            {
                return attached.Applied;
            }

            attached.Intercepting = wanted;

            // The cache is off while routing, so that routes see every request.
            var cache = session.SendAsync("Network.setCacheDisabled", new { cacheDisabled = routing });
            var fetch = routing || authenticating
                ? session.SendAsync("Fetch.enable", new
                {
                    patterns = new[] { new { urlPattern = "*", requestStage = "Request" } },
                    handleAuthRequests = authenticating,
                })
                : session.SendAsync("Fetch.disable");
            return attached.Applied = Task.WhenAll(cache, fetch);
        }
    }

    /// <summary>The last request of the navigation with this loader id.</summary>
    public Request? Navigation(string loaderId)
    {
        lock (_sync)
        {
            return _navigations.GetValueOrDefault(loaderId);
        }
    }

    /// <summary>Remembers that a route answered this request, so that a redirect it returned is routed too.</summary>
    public void MarkFulfilled(string networkId)
    {
        lock (_sync)
        {
            _fulfilled.Add(networkId);
        }
    }

    /// <summary>Fails everything that is still waiting, when the target closes.</summary>
    public void Close()
    {
        Request[] requests;
        lock (_sync)
        {
            requests = _requests.Values.ToArray();
            foreach (var (session, attached) in _sessions)
            {
                session.EventReceived -= attached.Handler;
            }

            _sessions.Clear();
        }

        foreach (var request in requests)
        {
            request.ResponseSource.TrySetResult(null);
            request.EndSource.TrySetResult("the target was closed");
        }
    }

    private void OnEvent(CdpSession session, string method, JsonElement parameters)
    {
        switch (method)
        {
            case "Network.requestWillBeSent":
                OnRequest(session, parameters);
                break;
            case "Network.requestWillBeSentExtraInfo":
                OnExtra(parameters, response: false);
                break;
            case "Network.responseReceivedExtraInfo":
                OnExtra(parameters, response: true);
                break;
            case "Network.responseReceived":
            case "Network.loadingFinished":
            case "Network.loadingFailed":
            case "Network.requestServedFromCache":
                OnProgress(session, method, parameters);
                break;
            case "Network.webSocketCreated":
                OnSocketCreated(parameters);
                break;
            case "Network.webSocketFrameSent":
            case "Network.webSocketFrameReceived":
            case "Network.webSocketFrameError":
            case "Network.webSocketClosed":
                OnSocketEvent(method, parameters);
                break;
            case "Fetch.requestPaused":
                _ = HandlePausedAsync(session, parameters);
                break;
            case "Fetch.authRequired":
                _ = HandleAuthAsync(session, parameters);
                break;
        }
    }

    private void OnRequest(CdpSession session, JsonElement parameters)
    {
        var id = parameters.GetProperty("requestId").GetString()!;
        var data = parameters.GetProperty("request");
        var frameId = parameters.TryGetProperty("frameId", out var f) ? f.GetString() : null;
        var loaderId = parameters.TryGetProperty("loaderId", out var l) ? l.GetString() : null;
        var type = parameters.TryGetProperty("type", out var t) ? t.GetString()!.ToLowerInvariant() : "other";
        var navigation = id == loaderId && type == "document";

        Request? previous = null;
        lock (_sync)
        {
            if (_requests.TryGetValue(id, out var existing))
            {
                if (!parameters.TryGetProperty("redirectResponse", out _))
                {
                    return;
                }

                previous = existing;
            }
        }

        if (previous is not null)
        {
            var redirect = CreateResponse(previous, parameters.GetProperty("redirectResponse"));
            previous.EndTimestamp = parameters.GetProperty("timestamp").GetDouble();
            SetResponse(previous, redirect);
        }

        var request = new Request(id, () => Timeout)
        {
            Url = data.GetProperty("url").GetString() ?? string.Empty,
            Method = data.GetProperty("method").GetString() ?? "GET",
            Headers = HttpHeaders.Parse(data.GetProperty("headers")),
            ResourceType = type,
            IsNavigationRequest = navigation,
            Page = _page,
            ServiceWorker = _serviceWorker,
            FrameId = frameId,
            InitialFrame = frameId is null ? null : _page?.FindFrame(frameId),
            RedirectedFrom = previous,
            Session = session,
            WallTime = parameters.GetProperty("wallTime").GetDouble(),
            Timestamp = parameters.GetProperty("timestamp").GetDouble(),
        };
        if (data.TryGetProperty("postData", out var post))
        {
            request.PostDataBytes = Encoding.UTF8.GetBytes(post.GetString() ?? string.Empty);
        }

        // The entries are the exact bytes; the string above is lossy for binary bodies.
        if (data.TryGetProperty("postDataEntries", out var entries))
        {
            var bytes = entries.EnumerateArray()
                .Where(e => e.TryGetProperty("bytes", out _))
                .SelectMany(e => Convert.FromBase64String(e.GetProperty("bytes").GetString()!))
                .ToArray();
            if (bytes.Length > 0)
            {
                request.PostDataBytes = bytes;
            }
        }

        if (previous is not null)
        {
            previous.RedirectedTo = request;
            Complete(previous, null);
        }

        List<(CdpSession, string, JsonElement)>? early;
        TaskCompletionSource<Request>? awaited;
        lock (_sync)
        {
            _requests[id] = request;
            if (navigation)
            {
                _navigations[id] = request;
            }

            if (_earlyRequestExtra.TryGetValue(id, out var requestExtra) && requestExtra.TryDequeue(out var headers))
            {
                request.ExtraHeaders = headers;
            }

            if (_earlyResponseExtra.TryGetValue(id, out var responseExtra) && responseExtra.TryDequeue(out var responseHeaders))
            {
                request.ExtraResponseHeaders = responseHeaders;
            }

            _early.Remove(id, out early);
            _awaited.Remove(id, out awaited);
        }

        _context.OnRequestStarted(request);
        awaited?.TrySetResult(request);
        foreach (var (from, method, progress) in early ?? [])
        {
            OnProgress(from, method, progress);
        }
    }

    private void OnExtra(JsonElement parameters, bool response)
    {
        var id = parameters.GetProperty("requestId").GetString()!;
        var headers = HttpHeaders.Parse(parameters.GetProperty("headers"));
        lock (_sync)
        {
            // Extra information belongs to the earliest hop of the redirect chain that has none yet.
            Request? target = null;
            for (var request = _requests.GetValueOrDefault(id); request is not null; request = request.RedirectedFrom)
            {
                if ((response ? request.ExtraResponseHeaders : request.ExtraHeaders) is null)
                {
                    target = request;
                }
            }

            if (target is null)
            {
                var buffer = response ? _earlyResponseExtra : _earlyRequestExtra;
                if (buffer.Count > Retained)
                {
                    buffer.Clear();
                }

                if (!buffer.TryGetValue(id, out var queue))
                {
                    buffer[id] = queue = new Queue<Dictionary<string, string>>();
                }

                queue.Enqueue(headers);
            }
            else if (response)
            {
                target.ExtraResponseHeaders = headers;
            }
            else
            {
                target.ExtraHeaders = headers;
            }
        }
    }

    private void OnProgress(CdpSession session, string method, JsonElement parameters)
    {
        var id = parameters.GetProperty("requestId").GetString()!;
        Request? request;
        lock (_sync)
        {
            if (!_requests.TryGetValue(id, out request))
            {
                // Sessions report independently; the end can be seen before the start.
                if (_early.Count > Retained)
                {
                    _early.Clear();
                }

                if (!_early.TryGetValue(id, out var list))
                {
                    _early[id] = list = new();
                }

                list.Add((session, method, parameters));
                return;
            }
        }

        if (request.EndSource.Task.IsCompleted)
        {
            return;
        }

        switch (method)
        {
            case "Network.requestServedFromCache":
                if (request.Response is { } cached)
                {
                    cached.FromCache = true;
                }

                break;
            case "Network.responseReceived":
                var responseJson = parameters.GetProperty("response");
                if (responseJson.TryGetProperty("timing", out var timing) && timing.ValueKind == JsonValueKind.Object)
                {
                    request.ResponseTiming = timing.Clone();
                }

                SetResponse(request, CreateResponse(request, responseJson));
                break;
            case "Network.loadingFinished":
                request.EndSession = session;
                request.EndTimestamp = parameters.GetProperty("timestamp").GetDouble();
                if (parameters.TryGetProperty("encodedDataLength", out var encoded) && encoded.ValueKind == JsonValueKind.Number)
                {
                    request.EncodedDataLength = encoded.GetDouble();
                }

                Complete(request, null);
                break;
            default:
                request.EndSession = session;
                request.EndTimestamp = parameters.GetProperty("timestamp").GetDouble();
                Complete(request, parameters.GetProperty("errorText").GetString() ?? "net::ERR_FAILED");
                break;
        }
    }

    private static Response CreateResponse(Request request, JsonElement data) => new(request)
    {
        Url = data.GetProperty("url").GetString() ?? string.Empty,
        Status = data.GetProperty("status").GetInt32(),
        StatusText = data.GetProperty("statusText").GetString() ?? string.Empty,
        Headers = HttpHeaders.Parse(data.GetProperty("headers")),
        MimeType = data.TryGetProperty("mimeType", out var mime) ? mime.GetString() ?? string.Empty : string.Empty,
        HttpVersion = data.TryGetProperty("protocol", out var protocol) ? protocol.GetString() ?? "HTTP/1.1" : "HTTP/1.1",
        RemoteAddress = data.TryGetProperty("remoteIPAddress", out var address) ? address.GetString() : null,
        FromServiceWorker = data.TryGetProperty("fromServiceWorker", out var worker) && worker.GetBoolean(),
        FromCache = data.TryGetProperty("fromDiskCache", out var disk) && disk.GetBoolean(),
        Timing = data.TryGetProperty("timing", out var timing) ? timing : null,
        RemotePort = data.TryGetProperty("remotePort", out var port) && port.TryGetInt32(out var portNumber) ? portNumber : null,
        SecurityInfo = data.TryGetProperty("securityDetails", out var security) ? security : null,
    };

    private void SetResponse(Request request, Response response)
    {
        request.Response = response;
        request.ResponseSource.TrySetResult(response);
        _context.OnResponse(response);
    }

    private void Complete(Request request, string? failure)
    {
        request.Failure = failure;
        request.ResponseSource.TrySetResult(request.Response);
        lock (_sync)
        {
            _finished.Enqueue(request.Id);
            while (_finished.Count > Retained)
            {
                var old = _finished.Dequeue();
                if (_requests.TryGetValue(old, out var done) && done.EndSource.Task.IsCompleted)
                {
                    _requests.Remove(old);
                    _navigations.Remove(old);
                    _fulfilled.Remove(old);
                }
            }
        }

        if (request.EndSource.TrySetResult(failure))
        {
            _context.OnRequestEnded(request);
        }
    }

    /// <summary>The Authorization value for requests to the URL that use credentials sent always; null otherwise.</summary>
    internal string? AlwaysAuthorization(string url) => _context.AlwaysAuthorization(url);

    private async Task HandleAuthAsync(CdpSession session, JsonElement parameters)
    {
        var fetchId = parameters.GetProperty("requestId").GetString()!;
        var challenge = parameters.GetProperty("authChallenge");
        var proxy = challenge.TryGetProperty("source", out var source) && source.GetString() == "Proxy";
        var credentials = _context.CredentialsFor(proxy, challenge.GetProperty("origin").GetString() ?? string.Empty);
        bool rejected;
        lock (_sync)
        {
            // Asked again for the same request: the credentials were wrong.
            rejected = !_answered.Add((fetchId, proxy));
            if (_answered.Count > Retained)
            {
                _answered.Clear();
            }
        }

        object answer = credentials is null ? new { response = "Default" }
            : rejected ? new { response = "CancelAuth" }
            : new { response = "ProvideCredentials", username = credentials.Username, password = credentials.Password };
        try
        {
            await session.SendAsync("Fetch.continueWithAuth", new { requestId = fetchId, authChallengeResponse = answer }).ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The request is gone.
        }
    }

    private async Task HandlePausedAsync(CdpSession session, JsonElement parameters)
    {
        var fetchId = parameters.GetProperty("requestId").GetString()!;
        try
        {
            var data = parameters.GetProperty("request");
            var url = data.GetProperty("url").GetString() ?? string.Empty;
            var networkId = parameters.TryGetProperty("networkId", out var n) ? n.GetString() : null;
            bool redirected;
            lock (_sync)
            {
                // Routes see the first request of a redirect chain only, unless a route made the redirect.
                redirected = parameters.TryGetProperty("redirectedRequestId", out _)
                    && (networkId is null || !_fulfilled.Contains(networkId));
            }

            var routes = redirected ? [] : _context.RoutesFor(_page, url);
            if (routes.Count == 0)
            {
                var authorization = _context.AlwaysAuthorization(url);
                object unchanged = authorization is null
                    ? new { requestId = fetchId }
                    : new { requestId = fetchId, headers = HttpHeaders.ToEntries(HttpHeaders.Parse(data.GetProperty("headers")).Where(h => !h.Key.Equals("authorization", StringComparison.OrdinalIgnoreCase)).Append(new KeyValuePair<string, string>("Authorization", authorization))) };
                await session.SendAsync("Fetch.continueRequest", unchanged).ConfigureAwait(false);
                return;
            }

            var request = await RequestForAsync(session, networkId, parameters).ConfigureAwait(false);
            await _context.RunRoutesAsync(routes, new InterceptedRequest(this, session, fetchId, networkId, request)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The request is gone, or a predicate, handler or override failed. Do not leave it hanging; this does
            // nothing when it has been resolved already.
            try
            {
                await session.SendAsync("Fetch.failRequest", new { requestId = fetchId, errorReason = "Failed" }).ConfigureAwait(false);
            }
            catch (WebwrightException)
            {
                // Already resolved.
            }
        }
    }

    /// <summary>The request the Network events describe, so that routes and events see the same object.</summary>
    private async Task<Request> RequestForAsync(CdpSession session, string? networkId, JsonElement paused)
    {
        var data = paused.GetProperty("request");
        var url = data.GetProperty("url").GetString() ?? string.Empty;
        if (networkId is not null)
        {
            Task<Request> pending;
            lock (_sync)
            {
                if (_requests.TryGetValue(networkId, out var known) && known.Url == url)
                {
                    return known;
                }

                if (!_awaited.TryGetValue(networkId, out var source))
                {
                    _awaited[networkId] = source = new TaskCompletionSource<Request>(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                pending = source.Task;
            }

            if (await Task.WhenAny(pending, Task.Delay(1000)).ConfigureAwait(false) == pending)
            {
                return await pending.ConfigureAwait(false);
            }
        }

        // No Network event for it: describe the request from the interception.
        var frameId = paused.TryGetProperty("frameId", out var f) ? f.GetString() : null;
        var type = paused.GetProperty("resourceType").GetString()!.ToLowerInvariant();
        var request = new Request(networkId ?? string.Empty, () => Timeout)
        {
            Url = url,
            Method = data.GetProperty("method").GetString() ?? "GET",
            Headers = HttpHeaders.Parse(data.GetProperty("headers")),
            ResourceType = type,
            Page = _page,
            ServiceWorker = _serviceWorker,
            FrameId = frameId,
            Session = session,
        };
        if (data.TryGetProperty("postData", out var post))
        {
            request.PostDataBytes = Encoding.UTF8.GetBytes(post.GetString() ?? string.Empty);
        }

        return request;
    }

    private void OnSocketCreated(JsonElement parameters)
    {
        var socket = new WebSocket(parameters.GetProperty("url").GetString() ?? string.Empty, _context.Events, () => Timeout);
        lock (_sync)
        {
            _sockets[parameters.GetProperty("requestId").GetString()!] = socket;
        }

        _context.OnWebSocket(_page, socket);
    }

    private void OnSocketEvent(string method, JsonElement parameters)
    {
        var id = parameters.GetProperty("requestId").GetString()!;
        WebSocket? socket;
        lock (_sync)
        {
            if (!_sockets.TryGetValue(id, out socket))
            {
                return;
            }

            if (method == "Network.webSocketClosed")
            {
                _sockets.Remove(id);
            }
        }

        switch (method)
        {
            case "Network.webSocketClosed":
                socket.MarkClosed();
                break;
            case "Network.webSocketFrameError":
                socket.Fail(parameters.GetProperty("errorMessage").GetString() ?? string.Empty);
                break;
            default:
                var frame = parameters.GetProperty("response");
                var payload = frame.GetProperty("payloadData").GetString() ?? string.Empty;
                var sent = method == "Network.webSocketFrameSent";
                var opcode = (int)frame.GetProperty("opcode").GetDouble();
                if (opcode is 1 or 2)
                {
                    socket.Add(opcode == 1
                        ? new WebSocketFrame(sent, payload, null)
                        : new WebSocketFrame(sent, null, Convert.FromBase64String(payload)));
                }

                break;
        }
    }

    private sealed class Attached(bool interceptable)
    {
        public bool Interceptable { get; } = interceptable;

        public (bool Enabled, bool Routing, bool Authenticating) Intercepting { get; set; }

        public Task Applied { get; set; } = Task.CompletedTask;

        public Action<string, JsonElement> Handler { get; set; } = null!;
    }
}

/// <summary>A request paused by the browser, and the means to resolve it.</summary>
internal sealed record InterceptedRequest(NetworkManager Manager, CdpSession Session, string FetchId, string? NetworkId, Request Request);
