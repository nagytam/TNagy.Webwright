using System.Net;
using System.Text;
using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Options for <see cref="Page.RouteAsync(string, Func{Route, Task}, RouteOptions?, CancellationToken)"/>.</summary>
public sealed class RouteOptions
{
    /// <summary>How many requests the route handles before it is removed. Null means no limit.</summary>
    public int? Times { get; set; }
}

/// <summary>A response made up by a route handler. Unset values come from <see cref="Response"/>, then from the defaults.</summary>
public sealed class RouteFulfillOptions
{
    /// <summary>Defaults to 200.</summary>
    public int? Status { get; set; }

    /// <summary>Replaces the headers of <see cref="Response"/>. Separate several Set-Cookie values with a newline.</summary>
    public IReadOnlyDictionary<string, string>? Headers { get; set; }

    public string? ContentType { get; set; }

    public string? Body { get; set; }

    public byte[]? BodyBytes { get; set; }

    /// <summary>Serialized as the body, with an application/json content type.</summary>
    public object? Json { get; set; }

    /// <summary>A file to send as the body; the content type follows its extension.</summary>
    public string? Path { get; set; }

    /// <summary>A real response to start from, usually from <see cref="Route.FetchAsync"/>.</summary>
    public ApiResponse? Response { get; set; }
}

/// <summary>Changes to a request before it goes on.</summary>
public sealed class RouteContinueOptions
{
    /// <summary>A URL with the same scheme to load instead. The page does not see a redirect.</summary>
    public string? Url { get; set; }

    public string? Method { get; set; }

    /// <summary>Replaces all headers. The browser still sets Cookie itself.</summary>
    public IReadOnlyDictionary<string, string>? Headers { get; set; }

    public string? PostData { get; set; }

    public byte[]? PostDataBytes { get; set; }
}

/// <summary>An exception a route handler threw. See <see cref="BrowserContext.RouteHandlerFailed"/>.</summary>
public sealed record RouteFailure(Request Request, Exception Exception);

/// <summary>An intercepted request. A handler resolves it by fulfilling, continuing, aborting or falling back.</summary>
public sealed class Route
{
    private readonly InterceptedRequest _intercepted;
    private readonly BrowserContext _context;
    private readonly RouteContinueOptions _overrides;
    private readonly Func<RouteContinueOptions, Task> _next;
    private int _handled;

    internal Route(InterceptedRequest intercepted, BrowserContext context, RouteContinueOptions overrides, Func<RouteContinueOptions, Task> next)
    {
        _intercepted = intercepted;
        _context = context;
        _overrides = overrides;
        _next = next;
    }

    /// <summary>The request as the page made it.</summary>
    public Request Request => _intercepted.Request;

    /// <summary>Answers the request without sending it.</summary>
    public async Task FulfillAsync(RouteFulfillOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new RouteFulfillOptions();
        var status = options.Status ?? options.Response?.Status ?? 200;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in options.Headers ?? options.Response?.Headers ?? HttpHeaders.Empty)
        {
            headers[name] = value;
        }

        byte[]? body = options.BodyBytes;
        var contentType = options.ContentType;
        if (body is null && options.Body is { } text)
        {
            body = Encoding.UTF8.GetBytes(text);
        }
        else if (body is null && options.Json is { } json)
        {
            body = JsonSerializer.SerializeToUtf8Bytes(json, Internal.Json.Options);
            contentType ??= "application/json";
        }
        else if (body is null && options.Path is { } path)
        {
            body = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            contentType ??= MimeTypes.ForPath(path);
        }
        else if (body is null && options.Response is { } response)
        {
            body = await response.BodyAsync(cancellationToken).ConfigureAwait(false);
        }

        if (contentType is not null)
        {
            headers["content-type"] = contentType;
        }

        // The body given here is already decoded, and its length is whatever it is.
        headers.Remove("content-encoding");
        headers.Remove("transfer-encoding");
        headers["content-length"] = (body?.Length ?? 0).ToString();

        Claim();
        if (_intercepted.NetworkId is { } id)
        {
            _intercepted.Manager.MarkFulfilled(id);
        }

        var phrase = Enum.IsDefined((HttpStatusCode)status) ? ((HttpStatusCode)status).ToString() : "Unknown";
        await _intercepted.Session.SendAsync(
            "Fetch.fulfillRequest",
            new
            {
                requestId = _intercepted.FetchId,
                responseCode = status,
                responsePhrase = phrase,
                responseHeaders = HttpHeaders.ToEntries(headers),
                body = Convert.ToBase64String(body ?? []),
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends the request on to the network, with changes if any. Later routes are not run.</summary>
    public Task ContinueAsync(RouteContinueOptions? options = null, CancellationToken cancellationToken = default)
    {
        var merged = Merge(_overrides, options);
        Claim();
        return ContinueAsync(_intercepted, merged, cancellationToken);
    }

    /// <summary>Passes the request to the next matching route; without one it goes to the network.</summary>
    public Task FallbackAsync(RouteContinueOptions? options = null)
    {
        var merged = Merge(_overrides, options);
        Claim();
        return _next(merged);
    }

    /// <summary>
    /// Fails the request. <paramref name="errorCode"/> is one of "aborted", "accessdenied", "addressunreachable",
    /// "blockedbyclient", "blockedbyresponse", "connectionaborted", "connectionclosed", "connectionfailed",
    /// "connectionrefused", "connectionreset", "internetdisconnected", "namenotresolved", "timedout" or "failed".
    /// </summary>
    public Task AbortAsync(string errorCode = "failed", CancellationToken cancellationToken = default)
    {
        var reason = errorCode switch
        {
            "aborted" => "Aborted",
            "accessdenied" => "AccessDenied",
            "addressunreachable" => "AddressUnreachable",
            "blockedbyclient" => "BlockedByClient",
            "blockedbyresponse" => "BlockedByResponse",
            "connectionaborted" => "ConnectionAborted",
            "connectionclosed" => "ConnectionClosed",
            "connectionfailed" => "ConnectionFailed",
            "connectionrefused" => "ConnectionRefused",
            "connectionreset" => "ConnectionReset",
            "internetdisconnected" => "InternetDisconnected",
            "namenotresolved" => "NameNotResolved",
            "timedout" => "TimedOut",
            "failed" => "Failed",
            _ => throw new ArgumentException($"Unknown error code \"{errorCode}\".", nameof(errorCode)),
        };
        Claim();
        return _intercepted.Session.SendAsync(
            "Fetch.failRequest", new { requestId = _intercepted.FetchId, errorReason = reason }, cancellationToken);
    }

    /// <summary>
    /// Performs the request from .NET, with the context's cookies, without resolving the route. Pass the result to
    /// <see cref="FulfillAsync"/>, possibly with changes.
    /// </summary>
    public Task<ApiResponse> FetchAsync(RouteFetchOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new RouteFetchOptions();
        var headers = Request.Headers.ToDictionary(h => h.Key, h => h.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in _overrides.Headers ?? HttpHeaders.Empty)
        {
            headers[name] = value;
        }

        foreach (var (name, value) in options.Headers ?? HttpHeaders.Empty)
        {
            headers[name] = value;
        }

        var hasBody = options.Data is not null || options.DataBytes is not null || options.Json is not null || options.Form is not null;
        return _context.ApiRequest.FetchAsync(
            options.Url ?? _overrides.Url ?? Request.Url,
            new ApiRequestOptions
            {
                Method = options.Method ?? _overrides.Method ?? Request.Method,
                Headers = headers,
                Data = options.Data,
                DataBytes = hasBody ? options.DataBytes : _overrides.PostDataBytes ?? Request.PostDataBytes,
                Json = options.Json,
                Form = options.Form,
                Params = options.Params,
                Timeout = options.Timeout,
                MaxRedirects = options.MaxRedirects,
                FailOnStatusCode = options.FailOnStatusCode,
            },
            cancellationToken);
    }

    internal static Task ContinueAsync(InterceptedRequest intercepted, RouteContinueOptions overrides, CancellationToken cancellationToken)
    {
        var postData = overrides.PostDataBytes ?? (overrides.PostData is { } text ? Encoding.UTF8.GetBytes(text) : null);
        return intercepted.Session.SendAsync(
            "Fetch.continueRequest",
            new
            {
                requestId = intercepted.FetchId,
                url = overrides.Url,
                method = overrides.Method,
                postData = postData is null ? null : Convert.ToBase64String(postData),
                headers = ContinueHeaders(intercepted, overrides),
            },
            cancellationToken);
    }

    // The headers to continue with: the overrides, or the request's own headers plus the credentials that are always sent.
    private static object? ContinueHeaders(InterceptedRequest intercepted, RouteContinueOptions overrides)
    {
        if (overrides.Headers is { } headers)
        {
            return HttpHeaders.ToEntries(headers.Where(h => !h.Key.Equals("cookie", StringComparison.OrdinalIgnoreCase)));
        }

        var authorization = intercepted.Manager.AlwaysAuthorization(intercepted.Request.Url);
        return authorization is null
            ? null
            : HttpHeaders.ToEntries(intercepted.Request.Headers
                .Where(h => !h.Key.Equals("authorization", StringComparison.OrdinalIgnoreCase))
                .Append(new KeyValuePair<string, string>("Authorization", authorization)));
    }

    private static RouteContinueOptions Merge(RouteContinueOptions first, RouteContinueOptions? second) => new()
    {
        Url = second?.Url ?? first.Url,
        Method = second?.Method ?? first.Method,
        Headers = second?.Headers ?? first.Headers,
        PostDataBytes = second?.PostDataBytes
            ?? (second?.PostData is { } text ? Encoding.UTF8.GetBytes(text) : first.PostDataBytes),
    };

    private void Claim()
    {
        if (Interlocked.Exchange(ref _handled, 1) == 1)
        {
            throw new WebwrightException($"The route for {Request.Url} has already been handled.");
        }
    }

    internal bool IsHandled => Volatile.Read(ref _handled) == 1;
}
