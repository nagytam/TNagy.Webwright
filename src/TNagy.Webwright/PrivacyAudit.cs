using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>What the visitor chose in the site's consent dialog.</summary>
public enum ConsentChoice
{
    Accepted,
    Rejected,
}

/// <summary>A rule checked by <see cref="PrivacyAudit"/>.</summary>
public enum PrivacyRule
{
    /// <summary>A non-essential cookie was set before the visitor chose anything.</summary>
    NonEssentialCookieBeforeConsent,

    /// <summary>A request went to a third party that is not allowed, before the visitor chose anything.</summary>
    ThirdPartyRequestBeforeConsent,

    /// <summary>A non-essential cookie was set after the visitor rejected.</summary>
    NonEssentialCookieAfterRejection,

    /// <summary>A request went to a third party that is not allowed, after the visitor rejected.</summary>
    ThirdPartyRequestAfterRejection,
}

/// <summary>One privacy problem. <see cref="Subject"/> is the cookie name or the request URL.</summary>
public sealed record PrivacyViolation(PrivacyRule Rule, string Subject, string Message);

/// <summary>A cookie the audit saw, with the phase it was set in.</summary>
public sealed record ObservedCookie(string Name, string Domain, bool BeforeConsent, bool Essential);

/// <summary>A request to a host other than the site's own. <see cref="Allowed"/> is true for hosts listed in <see cref="PrivacyAuditOptions.AllowedThirdParties"/>.</summary>
public sealed record ObservedRequest(string Url, string Host, bool BeforeConsent, bool Allowed);

/// <summary>The result of <see cref="PrivacyAudit.ReportAsync"/>.</summary>
public sealed record PrivacyReport(
    IReadOnlyList<PrivacyViolation> Violations,
    IReadOnlyList<ObservedCookie> Cookies,
    IReadOnlyList<ObservedRequest> ThirdPartyRequests)
{
    public bool Passed => Violations.Count == 0;

    public override string ToString() => Passed
        ? "No privacy violations."
        : string.Join(Environment.NewLine, Violations.Select(v => $"{v.Rule}: {v.Subject}: {v.Message}"));
}

/// <summary>What counts as strictly necessary, and which third parties may be contacted before consent.</summary>
public sealed class PrivacyAuditOptions
{
    /// <summary>
    /// Cookie names that are strictly necessary, such as a session cookie. A name ending in <c>*</c> matches any name
    /// with that prefix. Every other cookie counts as non-essential.
    /// </summary>
    public IReadOnlyCollection<string> EssentialCookies { get; init; } = [];

    /// <summary>
    /// Hosts that may be contacted without consent, such as a font CDN. An entry also covers its subdomains.
    /// </summary>
    public IReadOnlyCollection<string> AllowedThirdParties { get; init; } = [];

    /// <summary>The site's host. When not set, the host of the first document request after the audit starts is used.</summary>
    public string? SiteHost { get; init; }
}

/// <summary>
/// Checks the privacy rules of a site's consent flow (GDPR and the ePrivacy cookie rules). Start the audit before
/// navigating, record the visitor's choice with <see cref="ConsentGivenAsync"/>, then read the result with
/// <see cref="ReportAsync"/>.
/// <para>
/// Cookies are read from the browser context's cookie jar, so cookies set by scripts and by responses are seen when
/// they are present at the moment of a check. Requests are recorded for the page's own session; requests from
/// cross-origin iframes that run in another process are not seen. The audit does not look at local or session storage.
/// </para>
/// </summary>
public sealed class PrivacyAudit
{
    private readonly Page _page;
    private readonly object _sync = new();
    private readonly List<ObservedRequest> _requests = new();
    private readonly Dictionary<string, CookieRecord> _cookies = new(StringComparer.Ordinal);
    private PrivacyAuditOptions _options = new();
    private string? _siteHost;
    private bool _started;
    private bool _beforeConsent = true;
    private ConsentChoice? _choice;

    internal PrivacyAudit(Page page) => _page = page;

    private sealed record CookieRecord(string Name, string Domain, string Value, bool BeforeConsent);

    /// <summary>Starts recording requests and cookies. Call it before navigating to the page.</summary>
    public async Task StartAsync(PrivacyAuditOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (_started)
        {
            throw new InvalidOperationException("The privacy audit has already started.");
        }

        _options = options ?? new PrivacyAuditOptions();
        _siteHost = _options.SiteHost is { } host ? NormalizeHost(host) : null;
        _page.Session.EventReceived += OnEvent;
        await _page.Session.SendAsync("Network.enable", null, cancellationToken).ConfigureAwait(false);
        await ObserveCookiesAsync(cancellationToken).ConfigureAwait(false);
        _started = true;
    }

    /// <summary>
    /// Records the visitor's choice. Everything recorded before this call counts as before consent; everything after
    /// it counts as after the choice. Only the first call has an effect.
    /// </summary>
    public async Task ConsentGivenAsync(ConsentChoice choice, CancellationToken cancellationToken = default)
    {
        RequireStarted();
        await ObserveCookiesAsync(cancellationToken).ConfigureAwait(false);
        lock (_sync)
        {
            if (_choice is not null)
            {
                return;
            }

            _choice = choice;
            _beforeConsent = false;
        }
    }

    /// <summary>Checks everything recorded so far against the privacy rules.</summary>
    public async Task<PrivacyReport> ReportAsync(CancellationToken cancellationToken = default)
    {
        RequireStarted();
        await ObserveCookiesAsync(cancellationToken).ConfigureAwait(false);

        var violations = new List<PrivacyViolation>();
        var cookies = new List<ObservedCookie>();
        var requests = new List<ObservedRequest>();
        lock (_sync)
        {
            foreach (var cookie in _cookies.Values)
            {
                var essential = IsEssential(cookie.Name);
                cookies.Add(new ObservedCookie(cookie.Name, cookie.Domain, cookie.BeforeConsent, essential));
                if (essential)
                {
                    continue;
                }

                if (cookie.BeforeConsent)
                {
                    violations.Add(new PrivacyViolation(
                        PrivacyRule.NonEssentialCookieBeforeConsent,
                        cookie.Name,
                        $"Non-essential cookie set on {cookie.Domain} before the visitor chose."));
                }
                else if (_choice == ConsentChoice.Rejected)
                {
                    violations.Add(new PrivacyViolation(
                        PrivacyRule.NonEssentialCookieAfterRejection,
                        cookie.Name,
                        $"Non-essential cookie set on {cookie.Domain} after the visitor rejected."));
                }
            }

            foreach (var request in _requests)
            {
                requests.Add(request);
                if (request.Allowed)
                {
                    continue;
                }

                if (request.BeforeConsent)
                {
                    violations.Add(new PrivacyViolation(
                        PrivacyRule.ThirdPartyRequestBeforeConsent,
                        request.Url,
                        $"Request to {request.Host} before the visitor chose."));
                }
                else if (_choice == ConsentChoice.Rejected)
                {
                    violations.Add(new PrivacyViolation(
                        PrivacyRule.ThirdPartyRequestAfterRejection,
                        request.Url,
                        $"Request to {request.Host} after the visitor rejected."));
                }
            }
        }

        return new PrivacyReport(violations, cookies, requests);
    }

    private void RequireStarted()
    {
        if (!_started)
        {
            throw new InvalidOperationException("Call StartAsync before using the privacy audit.");
        }
    }

    private async Task ObserveCookiesAsync(CancellationToken cancellationToken)
    {
        var current = await _page.Context.CookiesAsync(cancellationToken).ConfigureAwait(false);
        lock (_sync)
        {
            foreach (var cookie in current)
            {
                var domain = cookie.Domain ?? string.Empty;
                var key = $"{domain}|{cookie.Path ?? string.Empty}|{cookie.Name}";
                var value = cookie.Value ?? string.Empty;
                // The first sighting decides the phase; a later change of value does not move it to the other side of consent.
                if (!_cookies.TryGetValue(key, out var known))
                {
                    _cookies[key] = new CookieRecord(cookie.Name, domain, value, _beforeConsent);
                }
                else if (known.Value != value)
                {
                    _cookies[key] = known with { Value = value };
                }
            }
        }
    }

    private void OnEvent(string method, JsonElement parameters)
    {
        if (method != "Network.requestWillBeSent" || !parameters.TryGetProperty("request", out var request))
        {
            return;
        }

        var url = request.TryGetProperty("url", out var u) ? u.GetString() ?? string.Empty : string.Empty;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return;
        }

        var host = NormalizeHost(uri.Host);
        var isDocument = parameters.TryGetProperty("type", out var type) && type.GetString() == "Document";
        lock (_sync)
        {
            if (_siteHost is null && isDocument)
            {
                _siteHost = host;
            }

            if (_siteHost is null || Covers(host, _siteHost))
            {
                return;
            }

            var allowed = _options.AllowedThirdParties.Any(allowedHost => Covers(host, NormalizeHost(allowedHost)));
            _requests.Add(new ObservedRequest(url, host, _beforeConsent, allowed));
        }
    }

    private bool IsEssential(string name)
    {
        foreach (var pattern in _options.EssentialCookies)
        {
            if (pattern.EndsWith('*')
                ? name.StartsWith(pattern[..^1], StringComparison.Ordinal)
                : string.Equals(name, pattern, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeHost(string host) => host.Trim().TrimStart('.').ToLowerInvariant();

    private static bool Covers(string host, string domain) =>
        host == domain || host.EndsWith("." + domain, StringComparison.Ordinal);
}
