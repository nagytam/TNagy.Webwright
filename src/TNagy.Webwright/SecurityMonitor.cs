using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>The TLS connection and certificate of a response.</summary>
public sealed record CertificateInfo(
    string Url,
    string Protocol,
    string Cipher,
    string SubjectName,
    string Issuer,
    IReadOnlyList<string> SubjectAlternativeNames,
    DateTimeOffset ValidFrom,
    DateTimeOffset ValidTo);

/// <summary>The kind of a <see cref="SecurityIssue"/>.</summary>
public enum SecurityIssueKind
{
    ContentSecurityPolicy,
    MixedContent,
    Cookie,
}

/// <summary>A security problem the browser reported.</summary>
/// <param name="Kind">What sort of problem it is.</param>
/// <param name="Url">The blocked or insecure resource, or the request a cookie belongs to. Empty when Chrome gives none, such as for inline scripts.</param>
/// <param name="Detail">
/// The violated CSP directive; the mixed content resolution (for example "MixedContentBlocked"); or the comma-separated
/// cookie exclusion and warning reasons (for example "ExcludeSameSiteNoneInsecure").
/// </param>
/// <param name="CookieName">The affected cookie, for cookie issues.</param>
public sealed record SecurityIssue(SecurityIssueKind Kind, string Url, string Detail, string? CookieName = null);

/// <summary>
/// Collects certificate details and security issues. Call <see cref="StartAsync"/> before navigating so that
/// certificates are captured; issues raised earlier for the current document are replayed by Chrome.
/// </summary>
public sealed class SecurityMonitor
{
    private readonly Page _page;
    private readonly object _sync = new();
    private readonly List<SecurityIssue> _issues = new();
    private readonly List<CertificateInfo> _certificates = new();
    private bool _started;

    internal SecurityMonitor(Page page)
    {
        _page = page;
        page.Session.EventReceived += OnEvent;
    }

    /// <summary>The issues reported so far.</summary>
    public IReadOnlyList<SecurityIssue> Issues
    {
        get
        {
            lock (_sync)
            {
                return _issues.ToArray();
            }
        }
    }

    /// <summary>
    /// The Content-Security-Policy violations reported since <see cref="StartAsync"/>: one per blocked resource or
    /// inline script, with the violated directive in <see cref="SecurityIssue.Detail"/>.
    /// </summary>
    public IReadOnlyList<SecurityIssue> CspViolations =>
        Issues.Where(i => i.Kind == SecurityIssueKind.ContentSecurityPolicy).ToArray();

    /// <summary>True after <see cref="StartAsync"/> has run. Violations and certificates are only recorded from then on.</summary>
    public bool IsStarted => _started;

    /// <summary>The certificate of every HTTPS response received since <see cref="StartAsync"/>.</summary>
    public IReadOnlyList<CertificateInfo> Certificates
    {
        get
        {
            lock (_sync)
            {
                return _certificates.ToArray();
            }
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_started)
        {
            return;
        }

        await _page.Session.SendAsync("Network.enable", null, cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("Audits.enable", null, cancellationToken).ConfigureAwait(false);
        _started = true;
    }

    /// <summary>Lets this page load sites with invalid certificates, such as a self-signed one on a test server.</summary>
    public async Task SetIgnoreCertificateErrorsAsync(bool ignore, CancellationToken cancellationToken = default)
    {
        await _page.Session.SendAsync("Security.enable", null, cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("Security.setIgnoreCertificateErrors", new { ignore }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The certificate last seen for the origin of <paramref name="url"/>, or null.</summary>
    public CertificateInfo? CertificateFor(string url)
    {
        var origin = new Uri(url).GetLeftPart(UriPartial.Authority);
        return Certificates.LastOrDefault(c => new Uri(c.Url).GetLeftPart(UriPartial.Authority) == origin);
    }

    /// <summary>Waits for an issue that matches <paramref name="predicate"/>. Chrome reports issues asynchronously.</summary>
    public Task<SecurityIssue> WaitForIssueAsync(Func<SecurityIssue, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return Waiter.PollAsync(
            _ => Task.FromResult(Issues.FirstOrDefault(predicate) is { } issue
                ? Attempt<SecurityIssue>.Done(issue)
                : Attempt<SecurityIssue>.Pending($"{Issues.Count} other issue(s) reported")),
            timeout ?? _page.DefaultTimeout,
            "waiting for a security issue",
            cancellationToken);
    }

    /// <summary>
    /// Checks the attributes (Secure, HttpOnly, SameSite and lifetime) of the cookies of the page's browser context, for
    /// the page's URL. See <see cref="CookieAttributeAudit"/>.
    /// </summary>
    public async Task<CookieAuditReport> CookieAttributesAsync(CookieAuditOptions? options = null, CancellationToken cancellationToken = default)
    {
        var cookies = await _page.Context.CookiesAsync(cancellationToken).ConfigureAwait(false);
        return CookieAttributeAudit.Evaluate(cookies, _page.Url, options);
    }

    /// <summary>
    /// Checks the scripts and stylesheets on the page as the DOM holds them now: third-party files need an integrity hash,
    /// the hash must be valid, and an element with integrity needs a crossorigin attribute. Call it after the page has
    /// loaded; scripts added later are not seen. See <see cref="SubresourceIntegrityAudit"/>.
    /// </summary>
    public async Task<SubresourceIntegrityReport> SubresourceIntegrityAsync(SubresourceIntegrityOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new SubresourceIntegrityOptions();
        var elements = await _page.EvaluateAsync<List<SubresourceElement>>(
            """
            (() => [...document.querySelectorAll('script[src], link[rel~="stylesheet"][href]')]
              .map(el => ({
                element: el.tagName.toLowerCase(),
                url: el.tagName === 'SCRIPT' ? el.src : el.href,
                integrity: el.getAttribute('integrity'),
                crossOrigin: el.getAttribute('crossorigin'),
              }))
              .filter(e => e.url))()
            """,
            cancellationToken).ConfigureAwait(false);
        var siteHost = options.SiteHost ?? HostOf(_page.Url)
            ?? throw new WebwrightException("The page has no host to compare against; set SubresourceIntegrityOptions.SiteHost.");
        return SubresourceIntegrityAudit.Evaluate(elements ?? [], siteHost, options.IncludeFirstParty);
    }

    /// <summary>
    /// Checks what the page keeps in localStorage and sessionStorage for its current origin, in the main frame. See
    /// <see cref="StorageContentAudit"/>. The report names keys and rules but never includes the values.
    /// </summary>
    public async Task<StorageAuditReport> StorageAsync(StorageAuditOptions? options = null, CancellationToken cancellationToken = default)
    {
        var entries = await _page.EvaluateAsync<List<StorageAreaItem>>(
            """
            (() => {
              const out = [];
              for (const [area, name] of [['local', 'localStorage'], ['session', 'sessionStorage']]) {
                let store;
                try { store = window[name]; } catch (e) { continue; }
                if (!store) continue;
                for (let i = 0; i < store.length; i++) {
                  const key = store.key(i);
                  out.push({ area, key, value: store.getItem(key) ?? '' });
                }
              }
              return out;
            })()
            """,
            cancellationToken).ConfigureAwait(false);
        return StorageContentAudit.Evaluate(entries ?? [], options);
    }

    private static string? HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri.Host : null;

    /// <summary>
    /// Checks the security headers of a response, usually the one <see cref="Page.GotoAsync"/> returned. The headers
    /// are read from the response, so this needs no <see cref="StartAsync"/>.
    /// </summary>
    public async Task<SecurityHeaderReport> CheckHeadersAsync(Response response, SecurityHeaderOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);
        var headers = await response.AllHeadersAsync(cancellationToken).ConfigureAwait(false);
        return SecurityHeaderAudit.Evaluate(response.Url, headers, options);
    }

    private void OnEvent(string method, JsonElement parameters)
    {
        if (method == "Network.responseReceived")
        {
            var response = parameters.GetProperty("response");
            if (response.TryGetProperty("securityDetails", out var details))
            {
                var certificate = new CertificateInfo(
                    Text(response, "url"),
                    Text(details, "protocol"),
                    Text(details, "cipher"),
                    Text(details, "subjectName"),
                    Text(details, "issuer"),
                    details.GetProperty("sanList").EnumerateArray().Select(s => s.GetString() ?? string.Empty).ToArray(),
                    DateTimeOffset.FromUnixTimeSeconds((long)details.GetProperty("validFrom").GetDouble()),
                    DateTimeOffset.FromUnixTimeSeconds((long)details.GetProperty("validTo").GetDouble()));
                lock (_sync)
                {
                    _certificates.Add(certificate);
                }
            }
        }
        else if (method == "Audits.issueAdded" && Parse(parameters.GetProperty("issue")) is { } issue)
        {
            lock (_sync)
            {
                _issues.Add(issue);
            }
        }
    }

    private static SecurityIssue? Parse(JsonElement issue)
    {
        var details = issue.GetProperty("details");
        switch (Text(issue, "code"))
        {
            case "ContentSecurityPolicyIssue" when details.TryGetProperty("contentSecurityPolicyIssueDetails", out var csp):
                return new SecurityIssue(SecurityIssueKind.ContentSecurityPolicy, Text(csp, "blockedURL"), Text(csp, "violatedDirective"));

            case "MixedContentIssue" when details.TryGetProperty("mixedContentIssueDetails", out var mixed):
                return new SecurityIssue(SecurityIssueKind.MixedContent, Text(mixed, "insecureURL"), Text(mixed, "resolutionStatus"));

            case "CookieIssue" when details.TryGetProperty("cookieIssueDetails", out var cookie):
                var reasons = new[] { "cookieExclusionReasons", "cookieWarningReasons" }
                    .SelectMany(name => cookie.TryGetProperty(name, out var list) ? list.EnumerateArray().Select(r => r.GetString()) : []);
                string? cookieName = null;
                if (cookie.TryGetProperty("cookie", out var affected))
                {
                    cookieName = Text(affected, "name");
                }
                else if (cookie.TryGetProperty("rawCookieLine", out var line))
                {
                    cookieName = line.GetString()?.Split('=')[0];
                }

                var url = cookie.TryGetProperty("request", out var request) ? Text(request, "url") : Text(cookie, "cookieUrl");
                return new SecurityIssue(SecurityIssueKind.Cookie, url, string.Join(",", reasons), cookieName);

            default:
                return null;
        }
    }

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? value.GetString() ?? string.Empty : string.Empty;
}
