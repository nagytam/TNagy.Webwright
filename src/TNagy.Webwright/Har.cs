using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Options for <see cref="BrowserContext.StartHar"/>.</summary>
public sealed class HarRecordOptions
{
    /// <summary>Record only requests whose URL matches this glob.</summary>
    public string? UrlGlob { get; set; }

    /// <summary>Leave response bodies out. Such a file cannot replay pages.</summary>
    public bool OmitContent { get; set; }
}

/// <summary>What HAR replay does with a request the archive does not have.</summary>
public enum HarNotFound
{
    /// <summary>Fail the request.</summary>
    Abort,

    /// <summary>Let other routes or the network handle it.</summary>
    Fallback,
}

/// <summary>Options for <see cref="BrowserContext.RouteFromHarAsync"/>.</summary>
public sealed class RouteFromHarOptions
{
    /// <summary>Replay only requests whose URL matches this glob. Defaults to all.</summary>
    public string? UrlGlob { get; set; }

    public HarNotFound NotFound { get; set; } = HarNotFound.Abort;

    /// <summary>Recording into the file is not supported; set to true only to see the error. Use StartHarAsync to record.</summary>
    public bool Update { get; set; }
}

/// <summary>Collects finished requests and writes them as HTTP Archive 1.2.</summary>
internal sealed class HarRecorder
{
    private readonly string _path;
    private readonly HarRecordOptions _options;
    private readonly string _browserVersion;
    private readonly UrlMatcher? _filter;
    private readonly List<Task<JsonObject>> _entries = new();

    public HarRecorder(string path, HarRecordOptions options, string browserVersion)
    {
        _path = Path.GetFullPath(path);
        _options = options;
        _browserVersion = browserVersion;
        _filter = options.UrlGlob is { } glob ? UrlMatcher.From(glob) : null;
    }

    public void Add(Request request)
    {
        if (request.Url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || _filter?.Matches(request.Url) == false)
        {
            return;
        }

        // The body is requested right away; the call above is on the protocol receive loop, so not from here.
        var entry = Task.Run(() => CreateEntryAsync(request));
        lock (_entries)
        {
            _entries.Add(entry);
        }
    }

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        Task<JsonObject>[] pending;
        lock (_entries)
        {
            pending = _entries.ToArray();
        }

        var entries = await Task.WhenAll(pending).WaitAsync(cancellationToken).ConfigureAwait(false);
        var ordered = entries.OrderBy(e => e["startedDateTime"]!.GetValue<string>(), StringComparer.Ordinal);
        var har = new JsonObject
        {
            ["log"] = new JsonObject
            {
                ["version"] = "1.2",
                ["creator"] = new JsonObject { ["name"] = "TNagy.Webwright", ["version"] = "1.0" },
                ["browser"] = new JsonObject { ["name"] = "Chromium", ["version"] = _browserVersion },
                ["entries"] = new JsonArray(ordered.ToArray<JsonNode?>()),
            },
        };
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        await File.WriteAllTextAsync(_path, har.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<JsonObject> CreateEntryAsync(Request request)
    {
        var response = request.Response;
        byte[]? body = null;
        if (response is not null && !_options.OmitContent && request.Failure is null && !response.IsRedirect)
        {
            try
            {
                body = await response.BodyAsync().ConfigureAwait(false);
            }
            catch (WebwrightException)
            {
                // Chrome no longer has it; the entry is recorded without content.
            }
            catch (TimeoutException)
            {
            }
        }

        var requestHeaders = request.CurrentHeaders;
        var responseHeaders = response?.CurrentHeaders ?? HttpHeaders.Empty;
        var url = Uri.TryCreate(request.Url, UriKind.Absolute, out var parsed) ? parsed : null;
        var total = Math.Max(0, (request.EndTimestamp - request.Timestamp) * 1000);
        var requestJson = new JsonObject
        {
            ["method"] = request.Method,
            ["url"] = request.Url,
            ["httpVersion"] = response?.HttpVersion ?? "HTTP/1.1",
            ["cookies"] = Cookies(requestHeaders.GetValueOrDefault("cookie")?.Split("; ") ?? []),
            ["headers"] = Headers(requestHeaders),
            ["queryString"] = Pairs((url?.Query.TrimStart('?') ?? string.Empty)
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Split('=', 2))
                .Select(p => (Uri.UnescapeDataString(p[0]), p.Length > 1 ? Uri.UnescapeDataString(p[1]) : string.Empty))),
            ["headersSize"] = -1,
            ["bodySize"] = request.PostDataBytes?.Length ?? 0,
        };
        if (request.PostDataBytes is { } post)
        {
            var (text, encoding) = Encode(post);
            var postData = new JsonObject
            {
                ["mimeType"] = requestHeaders.GetValueOrDefault("content-type") ?? "application/octet-stream",
                ["text"] = text,
            };
            if (encoding is not null)
            {
                postData["_encoding"] = encoding;
            }

            requestJson["postData"] = postData;
        }

        var content = new JsonObject
        {
            ["size"] = body?.Length ?? 0,
            ["mimeType"] = response?.MimeType ?? "x-unknown",
        };
        if (body is not null)
        {
            var (text, encoding) = Encode(body);
            content["text"] = text;
            if (encoding is not null)
            {
                content["encoding"] = encoding;
            }
        }

        var entry = new JsonObject
        {
            ["startedDateTime"] = DateTimeOffset.FromUnixTimeMilliseconds((long)(request.WallTime * 1000))
                .ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            ["time"] = total,
            ["request"] = requestJson,
            ["response"] = new JsonObject
            {
                ["status"] = response?.Status ?? -1,
                ["statusText"] = response?.StatusText ?? string.Empty,
                ["httpVersion"] = response?.HttpVersion ?? "HTTP/1.1",
                ["cookies"] = Cookies(responseHeaders.GetValueOrDefault("set-cookie")?.Split('\n').Select(c => c.Split(';')[0]) ?? []),
                ["headers"] = Headers(responseHeaders),
                ["content"] = content,
                ["redirectURL"] = responseHeaders.GetValueOrDefault("location") ?? string.Empty,
                ["headersSize"] = -1,
                ["bodySize"] = -1,
            },
            ["cache"] = new JsonObject(),
            ["timings"] = Timings(response, total),
            ["_resourceType"] = request.ResourceType,
        };
        if (response?.RemoteAddress is { Length: > 0 } address)
        {
            entry["serverIPAddress"] = address.Trim('[', ']');
        }

        if (request.Failure is { } failure)
        {
            entry["_failureText"] = failure;
        }

        return entry;
    }

    private static JsonObject Timings(Response? response, double total)
    {
        double send = 0, wait = total;
        if (response?.Timing is { } timing)
        {
            var sendStart = timing.GetProperty("sendStart").GetDouble();
            var sendEnd = timing.GetProperty("sendEnd").GetDouble();
            var headersEnd = timing.GetProperty("receiveHeadersEnd").GetDouble();
            send = Math.Max(0, sendEnd - sendStart);
            wait = Math.Max(0, headersEnd - sendEnd);
        }

        return new JsonObject { ["send"] = send, ["wait"] = wait, ["receive"] = Math.Max(0, total - send - wait) };
    }

    private static (string Text, string? Encoding) Encode(byte[] bytes)
    {
        try
        {
            var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            return text.Contains('\0') ? (Convert.ToBase64String(bytes), "base64") : (text, null);
        }
        catch (ArgumentException)
        {
            return (Convert.ToBase64String(bytes), "base64");
        }
    }

    private static JsonArray Headers(IReadOnlyDictionary<string, string> headers) =>
        Pairs(headers.SelectMany(h => h.Value.Split('\n').Select(v => (h.Key, v))));

    private static JsonArray Cookies(IEnumerable<string> cookies) =>
        Pairs(cookies.Select(c => c.Split('=', 2)).Where(c => c.Length == 2).Select(c => (c[0].Trim(), c[1])));

    private static JsonArray Pairs(IEnumerable<(string Name, string Value)> pairs) =>
        new(pairs.Select(p => (JsonNode?)new JsonObject { ["name"] = p.Name, ["value"] = p.Value }).ToArray());
}

/// <summary>A route handler that answers from an HTTP Archive.</summary>
internal sealed class HarReplay
{
    private readonly IReadOnlyList<Entry> _entries;
    private readonly HarNotFound _notFound;

    private HarReplay(IReadOnlyList<Entry> entries, HarNotFound notFound, UrlMatcher matcher)
    {
        _entries = entries;
        _notFound = notFound;
        Matcher = matcher;
    }

    public UrlMatcher Matcher { get; }

    public static async Task<HarReplay> LoadAsync(string path, RouteFromHarOptions options, CancellationToken cancellationToken)
    {
        var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        var entries = new List<Entry>();
        try
        {
            using var document = JsonDocument.Parse(text);
            foreach (var entry in document.RootElement.GetProperty("log").GetProperty("entries").EnumerateArray())
            {
                var request = entry.GetProperty("request");
                var response = entry.GetProperty("response");
                var status = response.GetProperty("status").GetInt32();
                if (status < 100)
                {
                    continue; // A request that failed.
                }

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var header in response.GetProperty("headers").EnumerateArray())
                {
                    var name = header.GetProperty("name").GetString()!;
                    var value = header.GetProperty("value").GetString() ?? string.Empty;
                    if (!name.StartsWith(':'))
                    {
                        headers[name] = headers.TryGetValue(name, out var earlier) ? earlier + "\n" + value : value;
                    }
                }

                var content = response.GetProperty("content");
                byte[] body = [];
                if (content.TryGetProperty("text", out var t) && t.GetString() is { } data)
                {
                    body = content.TryGetProperty("encoding", out var e) && e.GetString() == "base64"
                        ? Convert.FromBase64String(data)
                        : Encoding.UTF8.GetBytes(data);
                }

                byte[]? post = null;
                if (request.TryGetProperty("postData", out var postData) && postData.TryGetProperty("text", out var p))
                {
                    post = postData.TryGetProperty("_encoding", out var e) && e.GetString() == "base64"
                        ? Convert.FromBase64String(p.GetString()!)
                        : Encoding.UTF8.GetBytes(p.GetString() ?? string.Empty);
                }

                entries.Add(new Entry(
                    request.GetProperty("method").GetString()!,
                    request.GetProperty("url").GetString()!.Split('#')[0],
                    post,
                    status,
                    headers,
                    body));
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new WebwrightException($"\"{path}\" is not a readable HAR file: {ex.Message}", ex);
        }

        var matcher = UrlMatcher.From(options.UrlGlob ?? "**");
        return new HarReplay(entries, options.NotFound, matcher);
    }

    public Task HandleAsync(Route route)
    {
        var request = route.Request;
        var candidates = _entries.Where(e => e.Method == request.Method && e.Url == request.Url).ToArray();
        var body = request.PostDataBytes ?? [];
        var match = candidates.FirstOrDefault(e => body.AsSpan().SequenceEqual(e.PostData ?? []))
            ?? candidates.FirstOrDefault();
        if (match is null)
        {
            return _notFound == HarNotFound.Abort ? route.AbortAsync() : route.FallbackAsync();
        }

        return route.FulfillAsync(new RouteFulfillOptions { Status = match.Status, Headers = match.Headers, BodyBytes = match.Body });
    }

    private sealed record Entry(
        string Method, string Url, byte[]? PostData, int Status, IReadOnlyDictionary<string, string> Headers, byte[] Body);
}
