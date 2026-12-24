using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Options for a standalone <see cref="ApiRequestContext"/>.</summary>
public sealed class ApiRequestNewContextOptions
{
    /// <summary>Relative request URLs are resolved against this.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Headers sent with every request.</summary>
    public IReadOnlyDictionary<string, string>? ExtraHttpHeaders { get; set; }

    public string? UserAgent { get; set; }

    public bool IgnoreHttpsErrors { get; set; }

    /// <summary>Sent to a server that asks for them.</summary>
    public HttpCredentials? HttpCredentials { get; set; }

    public ProxySettings? Proxy { get; set; }

    /// <summary>Cookies to start with. The storage of origins is kept and handed on by <see cref="ApiRequestContext.StorageStateAsync"/>.</summary>
    public StorageState? StorageState { get; set; }

    /// <summary>A storage state file to start from.</summary>
    public string? StorageStatePath { get; set; }
}

/// <summary>One HTTP request made from .NET.</summary>
public class ApiRequestOptions
{
    public string? Method { get; set; }

    public IReadOnlyDictionary<string, string>? Headers { get; set; }

    /// <summary>A text body.</summary>
    public string? Data { get; set; }

    public byte[]? DataBytes { get; set; }

    /// <summary>Serialized as an application/json body.</summary>
    public object? Json { get; set; }

    /// <summary>Sent as an application/x-www-form-urlencoded body.</summary>
    public IReadOnlyDictionary<string, string>? Form { get; set; }

    /// <summary>Added to the query string.</summary>
    public IReadOnlyDictionary<string, string>? Params { get; set; }

    /// <summary>Milliseconds; zero means no limit.</summary>
    public double? Timeout { get; set; }

    /// <summary>Redirects followed before the request fails. 0 returns the redirect response itself.</summary>
    public int MaxRedirects { get; set; } = 20;

    /// <summary>Throw for statuses outside 200-399.</summary>
    public bool FailOnStatusCode { get; set; }
}

/// <summary>Changes to the intercepted request for <see cref="Route.FetchAsync"/>.</summary>
public sealed class RouteFetchOptions : ApiRequestOptions
{
    public string? Url { get; set; }
}

/// <summary>The response to a request made by an <see cref="ApiRequestContext"/>.</summary>
public sealed class ApiResponse
{
    private readonly byte[] _body;

    internal ApiResponse(string url, int status, string statusText, IReadOnlyDictionary<string, string> headers, byte[] body)
    {
        Url = url;
        Status = status;
        StatusText = statusText;
        Headers = headers;
        _body = body;
    }

    /// <summary>The final URL, after redirects.</summary>
    public string Url { get; }

    public int Status { get; }

    public string StatusText { get; }

    public bool Ok => Status is >= 200 and <= 299;

    /// <summary>Headers with case-insensitive names. Several Set-Cookie values are joined with a newline.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; }

    public Task<byte[]> BodyAsync(CancellationToken cancellationToken = default) => Task.FromResult(_body);

    public Task<string> TextAsync(CancellationToken cancellationToken = default) => Task.FromResult(Encoding.UTF8.GetString(_body));

    public Task<T?> JsonAsync<T>(CancellationToken cancellationToken = default) =>
        Task.FromResult(JsonSerializer.Deserialize<T>(_body, Json.Options));
}

/// <summary>Creates standalone API request contexts. Obtained from <see cref="Playwright.ApiRequest"/>.</summary>
public sealed class ApiRequest
{
    internal ApiRequest()
    {
    }

    /// <summary>A client with its own cookie jar.</summary>
    public async Task<ApiRequestContext> NewContextAsync(ApiRequestNewContextOptions? options = null)
    {
        options ??= new ApiRequestNewContextOptions();
        var state = options.StorageStatePath is { } path
            ? await StorageState.LoadAsync(path).ConfigureAwait(false)
            : options.StorageState;
        var cookies = new MemoryCookieStore();
        foreach (var cookie in state?.Cookies ?? [])
        {
            await cookies.SetAsync(cookie, CancellationToken.None).ConfigureAwait(false);
        }

        return new ApiRequestContext(options, cookies, () => 30_000) { Origins = state?.Origins ?? [] };
    }
}

/// <summary>
/// An HTTP client for testing APIs. <see cref="BrowserContext.ApiRequest"/> shares the browser context's cookies
/// in both directions; standalone ones keep their own.
/// </summary>
public sealed class ApiRequestContext : IAsyncDisposable
{
    private readonly ApiRequestNewContextOptions _options;
    private readonly ICookieStore _cookies;
    private readonly Func<double> _defaultTimeout;
    private readonly HttpClient _client;

    internal ApiRequestContext(ApiRequestNewContextOptions options, ICookieStore cookies, Func<double> defaultTimeout)
    {
        _options = options;
        _cookies = cookies;
        _defaultTimeout = defaultTimeout;

        // Redirects and cookies are handled here, so that every hop reads and writes the cookie store.
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
        };
        if (options.IgnoreHttpsErrors)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }

        if (options.Proxy is { } proxy)
        {
            handler.Proxy = new ApiProxy(proxy);
        }

        _client = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    internal ApiRequestNewContextOptions Options => _options;

    /// <summary>The browser context whose cookies this client shares.</summary>
    internal BrowserContext? BrowserContext { get; init; }

    internal List<OriginState> Origins { get; init; } = [];

    /// <summary>
    /// The cookies of this client. For <see cref="BrowserContext.ApiRequest"/> this is the context's
    /// <see cref="BrowserContext.StorageStateAsync"/>.
    /// </summary>
    public async Task<StorageState> StorageStateAsync(StorageStateOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (BrowserContext is { } context)
        {
            return await context.StorageStateAsync(options, cancellationToken).ConfigureAwait(false);
        }

        var state = new StorageState
        {
            Cookies = (await _cookies.GetAsync(cancellationToken).ConfigureAwait(false)).ToList(),
            Origins = Origins.ToList(),
        };
        if (options?.Path is { } path)
        {
            await state.SaveAsync(path, cancellationToken).ConfigureAwait(false);
        }

        return state;
    }

    public Task<ApiResponse> GetAsync(string url, ApiRequestOptions? options = null, CancellationToken cancellationToken = default) =>
        SendAsync("GET", url, options, cancellationToken);

    public Task<ApiResponse> PostAsync(string url, ApiRequestOptions? options = null, CancellationToken cancellationToken = default) =>
        SendAsync("POST", url, options, cancellationToken);

    public Task<ApiResponse> PutAsync(string url, ApiRequestOptions? options = null, CancellationToken cancellationToken = default) =>
        SendAsync("PUT", url, options, cancellationToken);

    public Task<ApiResponse> PatchAsync(string url, ApiRequestOptions? options = null, CancellationToken cancellationToken = default) =>
        SendAsync("PATCH", url, options, cancellationToken);

    public Task<ApiResponse> DeleteAsync(string url, ApiRequestOptions? options = null, CancellationToken cancellationToken = default) =>
        SendAsync("DELETE", url, options, cancellationToken);

    public Task<ApiResponse> HeadAsync(string url, ApiRequestOptions? options = null, CancellationToken cancellationToken = default) =>
        SendAsync("HEAD", url, options, cancellationToken);

    /// <summary>Performs a request with <see cref="ApiRequestOptions.Method"/>, GET by default.</summary>
    public Task<ApiResponse> FetchAsync(string url, ApiRequestOptions? options = null, CancellationToken cancellationToken = default) =>
        SendAsync(options?.Method ?? "GET", url, options, cancellationToken);

    private async Task<ApiResponse> SendAsync(string method, string url, ApiRequestOptions? options, CancellationToken cancellationToken)
    {
        options ??= new ApiRequestOptions();
        var target = _options.BaseUrl is { } baseUrl ? new Uri(new Uri(baseUrl), url) : new Uri(url, UriKind.Absolute);
        if (options.Params is { Count: > 0 } parameters)
        {
            var builder = new UriBuilder(target);
            var added = string.Join("&", parameters.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
            builder.Query = builder.Query.Length > 1 ? builder.Query[1..] + "&" + added : added;
            target = builder.Uri;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in _options.ExtraHttpHeaders ?? HttpHeaders.Empty)
        {
            headers[name] = value;
        }

        if (_options.UserAgent is { } userAgent)
        {
            headers.TryAdd("user-agent", userAgent);
        }

        foreach (var (name, value) in options.Headers ?? HttpHeaders.Empty)
        {
            headers[name] = value;
        }

        byte[]? body = options.DataBytes;
        if (body is null && options.Data is { } text)
        {
            body = Encoding.UTF8.GetBytes(text);
        }
        else if (body is null && options.Json is { } json)
        {
            body = JsonSerializer.SerializeToUtf8Bytes(json, Json.Options);
            headers.TryAdd("content-type", "application/json");
        }
        else if (body is null && options.Form is { } form)
        {
            body = await new FormUrlEncodedContent(form).ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            headers.TryAdd("content-type", "application/x-www-form-urlencoded");
        }

        ApiResponse? result = null;
        var verb = method.ToUpperInvariant();
        await Waiter.WithTimeoutAsync(options.Timeout ?? _defaultTimeout(), $"requesting {target}", async ct =>
        {
            var authenticated = false;
            for (var redirects = 0; ; redirects++)
            {
                using var message = await CreateMessageAsync(verb, target, headers, body, ct).ConfigureAwait(false);
                HttpResponseMessage response;
                try
                {
                    response = await _client.SendAsync(message, ct).ConfigureAwait(false);
                }
                catch (HttpRequestException ex)
                {
                    throw new WebwrightException($"{verb} {target} failed: {ex.Message}", ex);
                }

                using (response)
                {
                    await StoreCookiesAsync(target, response, ct).ConfigureAwait(false);
                    var status = (int)response.StatusCode;
                    if (status == 401 && !authenticated && Credentials(target, response) is { } credentials
                        && !headers.ContainsKey("authorization"))
                    {
                        headers["authorization"] = "Basic " + Convert.ToBase64String(
                            Encoding.UTF8.GetBytes($"{credentials.Username}:{credentials.Password}"));
                        headers.Remove("cookie");
                        authenticated = true;
                        redirects--;
                        continue;
                    }

                    if (status is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location && options.MaxRedirects > 0)
                    {
                        if (redirects == options.MaxRedirects)
                        {
                            throw new WebwrightException($"{verb} {target} was redirected more than {options.MaxRedirects} times.");
                        }

                        var next = new Uri(target, location);
                        if (next.GetLeftPart(UriPartial.Authority) != target.GetLeftPart(UriPartial.Authority))
                        {
                            headers.Remove("authorization");
                            headers.Remove("host");
                        }

                        headers.Remove("cookie");
                        if (status == 303 && verb != "HEAD" || status is 301 or 302 && verb == "POST")
                        {
                            verb = "GET";
                            body = null;
                            headers.Remove("content-type");
                        }

                        target = next;
                        continue;
                    }

                    result = new ApiResponse(
                        target.AbsoluteUri,
                        status,
                        response.ReasonPhrase ?? string.Empty,
                        Headers(response),
                        await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
                    return;
                }
            }
        }, cancellationToken).ConfigureAwait(false);

        if (options.FailOnStatusCode && result!.Status is < 200 or >= 400)
        {
            throw new WebwrightException($"{verb} {result.Url} returned {result.Status} {result.StatusText}.");
        }

        return result!;
    }

    private HttpCredentials? Credentials(Uri url, HttpResponseMessage response) =>
        _options.HttpCredentials is { } credentials
        && response.Headers.WwwAuthenticate.Any(c => c.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase))
        && (credentials.Origin is null
            || string.Equals(credentials.Origin.TrimEnd('/'), url.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            ? credentials
            : null;

    private async Task<HttpRequestMessage> CreateMessageAsync(
        string method, Uri url, IReadOnlyDictionary<string, string> headers, byte[]? body, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(new HttpMethod(method), url);
        if (body is not null)
        {
            message.Content = new ByteArrayContent(body);
        }

        foreach (var (name, value) in headers)
        {
            // These are decided by the client from the URL and the body.
            if (name.Equals("content-length", StringComparison.OrdinalIgnoreCase)
                || name.Equals("accept-encoding", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(':'))
            {
                continue;
            }

            if (!message.Headers.TryAddWithoutValidation(name, value))
            {
                message.Content ??= new ByteArrayContent([]);
                message.Content.Headers.TryAddWithoutValidation(name, value);
            }
        }

        if (!headers.ContainsKey("cookie"))
        {
            var cookies = (await _cookies.GetAsync(cancellationToken).ConfigureAwait(false))
                .Where(c => Applies(c, url))
                .OrderByDescending(c => c.Path?.Length ?? 0)
                .Select(c => $"{c.Name}={c.Value}")
                .ToArray();
            if (cookies.Length > 0)
            {
                message.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", cookies));
            }
        }

        return message;
    }

    private static Dictionary<string, string> Headers(HttpResponseMessage response)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in response.Headers.Concat(response.Content.Headers))
        {
            var separator = name.Equals("set-cookie", StringComparison.OrdinalIgnoreCase) ? "\n" : ", ";
            result[name] = string.Join(separator, values);
        }

        return result;
    }

    /// <summary>The cookie rules of RFC 6265: host-only and domain cookies, path boundaries, Secure and expiry.</summary>
    private static bool Applies(Cookie cookie, Uri url)
    {
        if (cookie.Expires is > 0 && cookie.Expires < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        {
            return false;
        }

        // Browsers treat loopback as secure even over http.
        if (cookie.Secure == true && url.Scheme != Uri.UriSchemeHttps && !url.IsLoopback)
        {
            return false;
        }

        var domain = cookie.Domain ?? string.Empty;
        var host = url.Host;
        var hostMatches = domain.StartsWith('.')
            ? host.Equals(domain[1..], StringComparison.OrdinalIgnoreCase) || host.EndsWith(domain, StringComparison.OrdinalIgnoreCase)
            : host.Equals(domain, StringComparison.OrdinalIgnoreCase);
        var path = string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path;
        var requested = url.AbsolutePath;
        return hostMatches
            && requested.StartsWith(path, StringComparison.Ordinal)
            && (requested.Length == path.Length || path.EndsWith('/') || requested[path.Length] == '/');
    }

    private async Task StoreCookiesAsync(Uri url, HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var lines))
        {
            return;
        }

        foreach (var line in lines)
        {
            if (ParseSetCookie(line, url) is { } cookie)
            {
                await _cookies.SetAsync(cookie, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static Cookie? ParseSetCookie(string line, Uri url)
    {
        var parts = line.Split(';');
        var pair = parts[0].Split('=', 2);
        if (pair.Length != 2 || pair[0].Trim().Length == 0)
        {
            return null;
        }

        var slash = url.AbsolutePath.LastIndexOf('/');
        var cookie = new Cookie
        {
            Name = pair[0].Trim(),
            Value = pair[1].Trim(),
            Domain = url.Host,
            Path = slash <= 0 ? "/" : url.AbsolutePath[..slash],
            Expires = -1,
        };
        double? maxAge = null;
        foreach (var part in parts.Skip(1))
        {
            var attribute = part.Split('=', 2);
            var value = attribute.Length > 1 ? attribute[1].Trim() : string.Empty;
            switch (attribute[0].Trim().ToLowerInvariant())
            {
                case "domain" when value.Length > 0:
                    var domain = value.TrimStart('.');
                    if (!url.Host.Equals(domain, StringComparison.OrdinalIgnoreCase)
                        && !url.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
                    {
                        return null; // A site cannot set cookies for another one.
                    }

                    cookie.Domain = "." + domain;
                    break;
                case "path" when value.StartsWith('/'):
                    cookie.Path = value;
                    break;
                case "expires" when DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expires):
                    cookie.Expires = Math.Max(1, expires.ToUnixTimeSeconds());
                    break;
                case "max-age" when long.TryParse(value, out var seconds):
                    maxAge = seconds <= 0 ? 1 : DateTimeOffset.UtcNow.ToUnixTimeSeconds() + seconds;
                    break;
                case "secure":
                    cookie.Secure = true;
                    break;
                case "httponly":
                    cookie.HttpOnly = true;
                    break;
                case "samesite":
                    cookie.SameSite = value.ToLowerInvariant() switch { "strict" => "Strict", "lax" => "Lax", "none" => "None", _ => null };
                    break;
            }
        }

        cookie.Expires = maxAge ?? cookie.Expires;
        return cookie;
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>A proxy with a Chrome-style bypass list: comma or semicolon separated host names and suffixes.</summary>
internal sealed class ApiProxy(ProxySettings settings) : IWebProxy
{
    private readonly Uri _server = new(settings.Server.Contains("://", StringComparison.Ordinal) ? settings.Server : "http://" + settings.Server);

    public ICredentials? Credentials { get; set; } = settings.Username is { } user ? new NetworkCredential(user, settings.Password) : null;

    public Uri GetProxy(Uri destination) => _server;

    public bool IsBypassed(Uri host)
    {
        var bypass = (settings.Bypass ?? string.Empty).Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (host.IsLoopback && !bypass.Contains("<-loopback>"))
        {
            return true;
        }

        return bypass.Any(pattern => pattern.StartsWith('.') || pattern.StartsWith("*.", StringComparison.Ordinal)
            ? host.Host.EndsWith(pattern.TrimStart('*'), StringComparison.OrdinalIgnoreCase)
            : host.Host.Equals(pattern, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Where an <see cref="ApiRequestContext"/> keeps its cookies.</summary>
internal interface ICookieStore
{
    Task<IReadOnlyList<Cookie>> GetAsync(CancellationToken cancellationToken);

    Task SetAsync(Cookie cookie, CancellationToken cancellationToken);
}

internal sealed class BrowserCookieStore(BrowserContext context) : ICookieStore
{
    public Task<IReadOnlyList<Cookie>> GetAsync(CancellationToken cancellationToken) => context.CookiesAsync(cancellationToken);

    public async Task SetAsync(Cookie cookie, CancellationToken cancellationToken)
    {
        try
        {
            await context.AddCookiesAsync([cookie], cancellationToken).ConfigureAwait(false);
        }
        catch (CdpException)
        {
            // The browser rejects some cookies, such as SameSite=None without Secure; a browser would drop them too.
        }
    }
}

internal sealed class MemoryCookieStore : ICookieStore
{
    private readonly List<Cookie> _cookies = new();

    public Task<IReadOnlyList<Cookie>> GetAsync(CancellationToken cancellationToken)
    {
        lock (_cookies)
        {
            return Task.FromResult<IReadOnlyList<Cookie>>(_cookies.ToArray());
        }
    }

    public Task SetAsync(Cookie cookie, CancellationToken cancellationToken)
    {
        lock (_cookies)
        {
            _cookies.RemoveAll(c => c.Name == cookie.Name && c.Domain == cookie.Domain && c.Path == cookie.Path);
            if (cookie.Expires is not > 0 || cookie.Expires > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            {
                _cookies.Add(cookie);
            }
        }

        return Task.CompletedTask;
    }
}
