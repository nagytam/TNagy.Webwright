using System.Text;
using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>
/// A request made by a page, popup, frame or worker. See <see cref="TNagy.Webwright.Page.Request"/>.
/// Each hop of a redirect chain is its own request.
/// </summary>
public sealed partial class Request
{
    private readonly Func<double> _timeout;

    internal Request(string id, Func<double> timeout)
    {
        Id = id;
        _timeout = timeout;
    }

    /// <summary>The absolute URL.</summary>
    public string Url { get; internal init; } = string.Empty;

    /// <summary>The HTTP method.</summary>
    public string Method { get; internal init; } = "GET";

    /// <summary>
    /// The headers as the page composed them, with case-insensitive names. Headers the network stack adds, such as
    /// Cookie, are only in <see cref="AllHeadersAsync"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string> Headers { get; internal init; } = HttpHeaders.Empty;

    /// <summary>The request body as text, or null.</summary>
    public string? PostData => PostDataBytes is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    /// <summary>The request body, or null.</summary>
    public byte[]? PostDataBytes { get; internal set; }

    /// <summary>Lower case, for example "document", "stylesheet", "image", "script", "xhr", "fetch", "websocket" or "other".</summary>
    public string ResourceType { get; internal init; } = "other";

    /// <summary>Whether this request navigates a frame.</summary>
    public bool IsNavigationRequest { get; internal init; }

    /// <summary>The page the request belongs to; null for requests of service workers.</summary>
    public Page? Page { get; internal init; }

    /// <summary>The frame that made or is navigated by the request, when the browser says.</summary>
    public Frame? Frame => InitialFrame ?? (FrameId is { } id ? Page?.FindFrame(id) : null);

    /// <summary>The service worker that made the request, or null.</summary>
    public Worker? ServiceWorker { get; internal init; }

    /// <summary>The request that was redirected to this one.</summary>
    public Request? RedirectedFrom { get; internal init; }

    /// <summary>The request this one was redirected to.</summary>
    public Request? RedirectedTo { get; internal set; }

    /// <summary>The network error, such as "net::ERR_FAILED", once the request has failed.</summary>
    public string? Failure { get; internal set; }

    /// <summary>The response, once one has arrived.</summary>
    public Response? Response { get; internal set; }

    /// <summary>Waits for the response. Null when the request failed without one.</summary>
    public Task<Response?> ResponseAsync(CancellationToken cancellationToken = default) =>
        ResponseSource.Task.WaitAsync(TimeSpan.FromMilliseconds(_timeout()), cancellationToken);

    /// <summary>Waits for the request to end, then returns every header that was sent.</summary>
    public async Task<IReadOnlyDictionary<string, string>> AllHeadersAsync(CancellationToken cancellationToken = default)
    {
        await WaitForEndAsync(cancellationToken).ConfigureAwait(false);
        return CurrentHeaders;
    }

    /// <summary>Deserializes a JSON request body.</summary>
    public T? PostDataJson<T>() => PostData is { } data ? JsonSerializer.Deserialize<T>(data, Json.Options) : default;

    /// <summary>The body as bytes, or null when there is none.</summary>
    public byte[]? PostDataBuffer => PostDataBytes;

    /// <summary>The body parsed as JSON, or null when there is none.</summary>
    public JsonElement? PostDataJSON() => PostData is { } data ? JsonSerializer.Deserialize<JsonElement>(data, Json.Options) : null;

    /// <summary>The response if it has already arrived, otherwise null. Does not wait, unlike <see cref="ResponseAsync"/>.</summary>
    public Response? ExistingResponse => Response;

    /// <summary>The value of a request header, or null when it is not set.</summary>
    public async Task<string?> HeaderValueAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var headers = await AllHeadersAsync(cancellationToken).ConfigureAwait(false);
        return headers.TryGetValue(name, out var value) ? value : null;
    }

    /// <summary>The request headers as name and value pairs.</summary>
    public async Task<IReadOnlyList<Header>> HeadersArrayAsync(CancellationToken cancellationToken = default) =>
        (await AllHeadersAsync(cancellationToken).ConfigureAwait(false)).Select(pair => new Header(pair.Key, pair.Value)).ToArray();

    internal string Id { get; }

    internal string? FrameId { get; init; }

    internal Frame? InitialFrame { get; init; }

    /// <summary>The session that reported the request, and the one that reported its end; the body lives in one of them.</summary>
    internal CdpSession? Session { get; init; }

    internal CdpSession? EndSession { get; set; }

    internal Dictionary<string, string>? ExtraHeaders { get; set; }

    internal Dictionary<string, string>? ExtraResponseHeaders { get; set; }

    /// <summary>Seconds since the Unix epoch.</summary>
    internal double WallTime { get; init; }

    /// <summary>Monotonic seconds, comparable with <see cref="EndTimestamp"/>.</summary>
    internal double Timestamp { get; init; }

    internal double EndTimestamp { get; set; }

    internal IReadOnlyDictionary<string, string> CurrentHeaders =>
        ExtraHeaders is { } extra ? HttpHeaders.Merge(Headers, extra) : Headers;

    internal TaskCompletionSource<Response?> ResponseSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes with the error text, or null when the request succeeded.</summary>
    internal TaskCompletionSource<string?> EndSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Task<string?> WaitForEndAsync(CancellationToken cancellationToken) =>
        EndSource.Task.WaitAsync(TimeSpan.FromMilliseconds(_timeout()), cancellationToken);

    /// <summary>A short description, for messages.</summary>
    public override string ToString() => $"{Method} {Url}";
}

/// <summary>The response to a <see cref="TNagy.Webwright.Request"/>.</summary>
public sealed class Response
{
    private byte[]? _body;

    internal Response(Request request) => Request = request;

    /// <summary>The request this answers.</summary>
    public Request Request { get; }

    /// <summary>The absolute URL.</summary>
    public string Url { get; internal init; } = string.Empty;

    /// <summary>The HTTP status code.</summary>
    public int Status { get; internal init; }

    /// <summary>The HTTP status text.</summary>
    public string StatusText { get; internal init; } = string.Empty;

    /// <summary>Whether the status is 200-299 (or 0, as for file URLs).</summary>
    public bool Ok => Status is 0 or (>= 200 and <= 299);

    /// <summary>Headers with case-insensitive names. Several values of one header are joined with a newline.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; internal init; } = HttpHeaders.Empty;

    /// <summary>The frame that made the request, when the browser says.</summary>
    public Frame? Frame => Request.Frame;

    /// <summary>Whether a service worker produced the response.</summary>
    public bool FromServiceWorker { get; internal init; }

    /// <summary>Whether the response came from the memory or disk cache.</summary>
    public bool FromCache { get; internal set; }

    /// <summary>The media type the browser gave the response.</summary>
    public string MimeType { get; internal init; } = string.Empty;

    internal string HttpVersion { get; init; } = "HTTP/1.1";

    internal string? RemoteAddress { get; init; }

    internal JsonElement? Timing { get; init; }

    internal int? RemotePort { get; init; }

    internal JsonElement? SecurityInfo { get; init; }

    internal bool IsRedirect => Status is >= 300 and <= 399 && Status != 304;

    /// <summary>Every header received, Set-Cookie included. Waits for the request to end.</summary>
    public async Task<IReadOnlyDictionary<string, string>> AllHeadersAsync(CancellationToken cancellationToken = default)
    {
        await Request.WaitForEndAsync(cancellationToken).ConfigureAwait(false);
        return CurrentHeaders;
    }

    internal IReadOnlyDictionary<string, string> CurrentHeaders =>
        Request.ExtraResponseHeaders is { } extra ? HttpHeaders.Merge(Headers, extra) : Headers;

    /// <summary>Waits until the body has been received. Returns the network error, or null on success.</summary>
    public Task<string?> FinishedAsync(CancellationToken cancellationToken = default) => Request.WaitForEndAsync(cancellationToken);

    /// <summary>The value of a response header, or null when it is not set. A header sent more than once reports one value.</summary>
    public async Task<string?> HeaderValueAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var headers = await AllHeadersAsync(cancellationToken).ConfigureAwait(false);
        return headers.TryGetValue(name, out var value) ? value : null;
    }

    /// <summary>The values of a response header. Holds at most one, see <see cref="HeaderValueAsync"/>.</summary>
    public async Task<IReadOnlyList<string>> HeaderValuesAsync(string name, CancellationToken cancellationToken = default)
    {
        var value = await HeaderValueAsync(name, cancellationToken).ConfigureAwait(false);
        return value is null ? Array.Empty<string>() : new[] { value };
    }

    /// <summary>The response headers as name and value pairs.</summary>
    public async Task<IReadOnlyList<Header>> HeadersArrayAsync(CancellationToken cancellationToken = default) =>
        (await AllHeadersAsync(cancellationToken).ConfigureAwait(false)).Select(pair => new Header(pair.Key, pair.Value)).ToArray();

    /// <summary>The HTTP version the browser reported, such as "HTTP/1.1" or "h2".</summary>
    public Task<string> HttpVersionAsync(CancellationToken cancellationToken = default) => Task.FromResult(HttpVersion);

    /// <summary>The address of the server, or null when the browser did not report one.</summary>
    public Task<ServerAddress?> ServerAddrAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<ServerAddress?>(RemoteAddress is { Length: > 0 } ip && RemotePort is { } port ? new ServerAddress(ip, port) : null);

    /// <summary>The TLS details of an HTTPS response, or null when there are none.</summary>
    public Task<ResponseSecurityDetails?> SecurityDetailsAsync(CancellationToken cancellationToken = default)
    {
        if (SecurityInfo is not { ValueKind: JsonValueKind.Object } info)
        {
            return Task.FromResult<ResponseSecurityDetails?>(null);
        }

        return Task.FromResult<ResponseSecurityDetails?>(new ResponseSecurityDetails(
            Text(info, "issuer"),
            Text(info, "protocol"),
            Text(info, "subjectName"),
            Number(info, "validFrom"),
            Number(info, "validTo")));
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static double Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetDouble(out var number) ? number : 0;

    /// <summary>
    /// The decoded body. Text bodies are returned as UTF-8. Chrome discards bodies when the page navigates away,
    /// so read them before that.
    /// </summary>
    public async Task<byte[]> BodyAsync(CancellationToken cancellationToken = default)
    {
        if (_body is { } cached)
        {
            return cached;
        }

        if (IsRedirect)
        {
            throw new WebwrightException($"A redirect response has no body: {Url}");
        }

        if (await FinishedAsync(cancellationToken).ConfigureAwait(false) is { } failure)
        {
            throw new WebwrightException($"The body of {Url} is unavailable: {failure}");
        }

        var first = Request.EndSession ?? Request.Session!;
        JsonElement result;
        try
        {
            result = await first.SendAsync("Network.getResponseBody", new { requestId = Request.Id }, cancellationToken).ConfigureAwait(false);
        }
        catch (CdpException) when (Request.Session is { } other && other != first)
        {
            result = await other.SendAsync("Network.getResponseBody", new { requestId = Request.Id }, cancellationToken).ConfigureAwait(false);
        }

        var body = result.GetProperty("body").GetString() ?? string.Empty;
        return _body = result.GetProperty("base64Encoded").GetBoolean() ? Convert.FromBase64String(body) : Encoding.UTF8.GetBytes(body);
    }

    /// <summary>The body as UTF-8 text.</summary>
    public async Task<string> TextAsync(CancellationToken cancellationToken = default) =>
        Json.TextOf(await BodyAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>Deserializes a JSON body.</summary>
    public async Task<T?> JsonAsync<T>(CancellationToken cancellationToken = default) =>
        Json.Deserialize<T>(await BodyAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>A short description, for messages.</summary>
    public override string ToString() => $"{Status} {Url}";
}
