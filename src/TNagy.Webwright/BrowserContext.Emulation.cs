using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>Emulation settings of the context and the changes that can be made to them.</summary>
public sealed partial class BrowserContext
{
    private Dictionary<string, string> _extraHeaders = new(StringComparer.OrdinalIgnoreCase);

    internal bool IsOffline { get; private set; }

    internal Geolocation? Geolocation { get; private set; }

    /// <summary>The proxy this context's traffic goes through, its own or the browser's.</summary>
    private ProxySettings? Proxy => _options.Proxy ?? Browser.Proxy;

    internal bool StrictSelectors => _options.StrictSelectors;

    internal bool HasCredentials =>
        _options.HttpCredentials is not null || _options.HttpCredentialsList is { Count: > 0 } || Proxy?.Username is not null;

    /// <summary>Replaces the headers sent with every request of the context.</summary>
    public Task SetExtraHttpHeadersAsync(IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(headers);
        _extraHeaders = new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        if (_apiRequest is { } api)
        {
            api.Options.ExtraHttpHeaders = ApiHeaders();
        }

        return Task.WhenAll(
            AttachedPages().Select(page => page.ApplyExtraHeadersAsync(cancellationToken))
                .Concat(ServiceWorkerSessions().Select(session => Ignore(session.SendAsync(
                    "Network.setExtraHTTPHeaders", new { headers = ExtraHttpHeaders() }, cancellationToken)))));
    }

    /// <summary>Emulates a lost, or restored, network connection for every page and service worker of the context.</summary>
    public Task SetOfflineAsync(bool offline, CancellationToken cancellationToken = default)
    {
        IsOffline = offline;
        return Task.WhenAll(
            AttachedPages().Select(page => page.ApplyNetworkConditionsAsync(cancellationToken))
                .Concat(ServiceWorkerSessions().Select(session => Ignore(EmulateOfflineAsync(session, offline, cancellationToken)))));
    }

    /// <summary>
    /// Sets the position <c>navigator.geolocation</c> reports in every page, or with null removes it. Pages also need
    /// the "geolocation" permission.
    /// </summary>
    public Task SetGeolocationAsync(Geolocation? geolocation, CancellationToken cancellationToken = default)
    {
        Validate(geolocation);
        Geolocation = geolocation;
        return Task.WhenAll(AttachedPages().Select(page => page.ApplyGeolocationAsync(cancellationToken)));
    }

    /// <summary>Takes back every permission granted to the context.</summary>
    public Task ClearPermissionsAsync(CancellationToken cancellationToken = default) =>
        Browser.Connection.SendAsync("Browser.resetPermissions", new { browserContextId = Id }, null, cancellationToken);

    internal static void Validate(Geolocation? geolocation)
    {
        if (geolocation is null)
        {
            return;
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(geolocation.Latitude, -90);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(geolocation.Latitude, 90);
        ArgumentOutOfRangeException.ThrowIfLessThan(geolocation.Longitude, -180);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(geolocation.Longitude, 180);
        ArgumentOutOfRangeException.ThrowIfNegative(geolocation.Accuracy);
    }

    private void InitializeEmulation()
    {
        _extraHeaders = new Dictionary<string, string>(_options.ExtraHttpHeaders ?? HttpHeaders.Empty, StringComparer.OrdinalIgnoreCase);
        IsOffline = _options.Offline;
        Geolocation = _options.Geolocation;
    }

    /// <summary>A copy of the context's extra headers.</summary>
    internal Dictionary<string, string> ExtraHttpHeaders() => new(_extraHeaders, StringComparer.OrdinalIgnoreCase);

    internal object UserAgentParameters()
    {
        var userAgent = _options.UserAgent ?? Browser.UserAgent;
        object? metadata = null;
        if (_options.IsMobile && Regex.Match(userAgent, @"Android ([\d.]+)") is { Success: true } android)
        {
            // Without this an overridden User-Agent reports no client hints at all.
            metadata = new
            {
                platform = "Android",
                platformVersion = android.Groups[1].Value,
                architecture = string.Empty,
                model = string.Empty,
                mobile = true,
            };
        }

        return new { userAgent, acceptLanguage = _options.Locale, userAgentMetadata = metadata };
    }

    /// <summary>The Authorization value to send with every request to <paramref name="url"/>, when the first matching credentials use <see cref="HttpCredentialsSend.Always"/>.</summary>
    internal string? AlwaysAuthorization(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        var origin = uri.GetLeftPart(UriPartial.Authority);
        var all = _options.HttpCredentials is { } first ? new[] { first }.Concat(_options.HttpCredentialsList ?? []) : (_options.HttpCredentialsList ?? []);
        var match = all.FirstOrDefault(c => c.Origin is null || string.Equals(c.Origin.TrimEnd('/'), origin, StringComparison.OrdinalIgnoreCase));
        return match is { Send: HttpCredentialsSend.Always }
            ? "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(match.Username + ":" + match.Password))
            : null;
    }

    internal HttpCredentials? CredentialsFor(bool proxy, string origin)
    {
        if (proxy)
        {
            return Proxy is { Username: { } username } settings ? new HttpCredentials(username, settings.Password ?? string.Empty) : null;
        }

        if (_options.HttpCredentials is { } credentials
            && (credentials.Origin is null || string.Equals(credentials.Origin.TrimEnd('/'), origin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)))
        {
            return credentials;
        }

        return _options.HttpCredentialsList?.FirstOrDefault(candidate =>
            candidate.Origin is null || string.Equals(candidate.Origin.TrimEnd('/'), origin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
    }

    // ----- Base URL -----

    private static readonly Regex HasScheme = new("^[a-zA-Z][a-zA-Z0-9+.-]*:", RegexOptions.CultureInvariant);

    /// <summary>Resolves a relative URL against <see cref="BrowserNewContextOptions.BaseUrl"/>.</summary>
    internal string ResolveUrl(string url) =>
        _options.BaseUrl is { } baseUrl && !HasScheme.IsMatch(url) ? new Uri(new Uri(baseUrl), url).AbsoluteUri : url;

    /// <summary>Like <see cref="ResolveUrl"/> for a glob, which must not be escaped. A leading wildcard is left alone.</summary>
    internal string ResolveGlob(string glob)
    {
        if (_options.BaseUrl is not { } baseUrl || string.IsNullOrEmpty(glob) || glob[0] == '*' || HasScheme.IsMatch(glob))
        {
            return glob;
        }

        var parsed = new Uri(baseUrl);
        var prefix = glob[0] == '/' ? parsed.GetLeftPart(UriPartial.Authority) : new Uri(parsed, ".").AbsoluteUri;
        return prefix + glob;
    }

    // ----- Service workers -----

    private List<Task> ApplyServiceWorkerEmulation(CdpSession session)
    {
        var tasks = new List<Task>();
        void Send(string method, object parameters) => tasks.Add(Ignore(session.SendAsync(method, parameters)));

        if (_options.UserAgent is not null || _options.Locale is not null)
        {
            Send("Emulation.setUserAgentOverride", UserAgentParameters());
        }

        if (_options.Locale is { } locale)
        {
            Send("Emulation.setLocaleOverride", new { locale });
        }

        if (_options.TimezoneId is { } timezoneId)
        {
            Send("Emulation.setTimezoneOverride", new { timezoneId });
        }

        if (_extraHeaders.Count > 0)
        {
            Send("Network.setExtraHTTPHeaders", new { headers = ExtraHttpHeaders() });
        }

        if (IsOffline)
        {
            tasks.Add(Ignore(EmulateOfflineAsync(session, true, CancellationToken.None)));
        }

        return tasks;
    }

    private static Task EmulateOfflineAsync(CdpSession session, bool offline, CancellationToken cancellationToken) =>
        session.SendAsync(
            "Network.emulateNetworkConditions",
            new { offline, latency = 0, downloadThroughput = -1, uploadThroughput = -1 },
            cancellationToken);

    private static async Task Ignore(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // Not supported by the target, or the target went away.
        }
    }

    private Page[] AttachedPages()
    {
        lock (_pages)
        {
            return _attached.Values.ToArray();
        }
    }

    private CdpSession[] ServiceWorkerSessions()
    {
        lock (_pages)
        {
            return _serviceWorkers.Values.Select(w => w.Session).ToArray();
        }
    }
}
