namespace TNagy.Webwright;

/// <summary>A rule checked by <see cref="CookieAttributeAudit"/>.</summary>
public enum CookieRule
{
    /// <summary>The site is served over HTTPS but the cookie is not marked Secure.</summary>
    MissingSecure,

    /// <summary>SameSite=None without Secure: browsers reject such a cookie.</summary>
    SameSiteNoneWithoutSecure,

    /// <summary>A session or authentication cookie that scripts can read (HttpOnly is not set).</summary>
    SessionCookieScriptReadable,

    /// <summary>The cookie lives longer than <see cref="CookieAuditOptions.MaxLifetimeDays"/>.</summary>
    LifetimeTooLong,
}

/// <summary>One cookie attribute problem.</summary>
public sealed record CookieViolation(CookieRule Rule, string Name, string Domain, string Message);

/// <summary>The result of <see cref="CookieAttributeAudit.Evaluate"/>.</summary>
public sealed record CookieAuditReport(IReadOnlyList<CookieViolation> Violations, int CookiesChecked)
{
    public bool Passed => Violations.Count == 0;

    public override string ToString() => Passed
        ? $"No cookie attribute problems in {CookiesChecked} cookie(s)."
        : string.Join(Environment.NewLine, Violations.Select(v => $"{v.Rule}: {v.Name} ({v.Domain}): {v.Message}"));
}

/// <summary>Which cookie attributes <see cref="CookieAttributeAudit"/> requires.</summary>
public sealed class CookieAuditOptions
{
    /// <summary>Require Secure on every cookie when the site is HTTPS. On by default.</summary>
    public bool RequireSecure { get; init; } = true;

    /// <summary>
    /// Fragments of cookie names that mark a session or authentication cookie, matched without regard to case. Such a
    /// cookie must be HttpOnly. Only names are used to decide this, so a cookie with another name is not checked.
    /// </summary>
    public IReadOnlyCollection<string> SessionNameFragments { get; init; } =
        ["session", "sess", "sid", "auth", "token", "jwt"];

    /// <summary>
    /// The longest lifetime allowed for a persistent cookie. Chrome caps cookie lifetimes at 400 days, so that is the default.
    /// </summary>
    public int MaxLifetimeDays { get; init; } = 400;

    /// <summary>
    /// Cookie names to leave out. An entry ending in <c>*</c> matches any name with that prefix.
    /// </summary>
    public IReadOnlyCollection<string> IgnoreNames { get; init; } = [];
}

/// <summary>Checks the attributes of cookies (Secure, HttpOnly, SameSite, lifetime). Pure; no browser needed.</summary>
public static class CookieAttributeAudit
{
    /// <summary>Checks <paramref name="cookies"/> for the site at <paramref name="siteUrl"/>.</summary>
    public static CookieAuditReport Evaluate(
        IEnumerable<Cookie> cookies,
        string siteUrl,
        CookieAuditOptions? options = null,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(cookies);
        ArgumentException.ThrowIfNullOrEmpty(siteUrl);
        options ??= new CookieAuditOptions();
        var clock = now ?? DateTimeOffset.UtcNow;
        var httpsSite = Uri.TryCreate(siteUrl, UriKind.Absolute, out var site) && site.Scheme == "https";

        var violations = new List<CookieViolation>();
        var checkedCount = 0;
        foreach (var cookie in cookies)
        {
            if (IsIgnored(cookie.Name, options.IgnoreNames))
            {
                continue;
            }

            checkedCount++;
            var domain = cookie.Domain ?? string.Empty;
            void Add(CookieRule rule, string message) => violations.Add(new CookieViolation(rule, cookie.Name, domain, message));

            if (options.RequireSecure && httpsSite && cookie.Secure != true)
            {
                Add(CookieRule.MissingSecure, "not marked Secure, although the site uses HTTPS.");
            }

            if (string.Equals(cookie.SameSite, "None", StringComparison.OrdinalIgnoreCase) && cookie.Secure != true)
            {
                Add(CookieRule.SameSiteNoneWithoutSecure, "SameSite=None needs Secure, or browsers reject the cookie.");
            }

            if (IsSessionName(cookie.Name, options.SessionNameFragments) && cookie.HttpOnly != true)
            {
                Add(CookieRule.SessionCookieScriptReadable, "looks like a session or authentication cookie but is not HttpOnly.");
            }

            if (cookie.Expires is double expires && expires > 0)
            {
                var lifetime = DateTimeOffset.FromUnixTimeSeconds((long)expires) - clock;
                if (lifetime.TotalDays > options.MaxLifetimeDays)
                {
                    Add(CookieRule.LifetimeTooLong, $"expires in {Math.Floor(lifetime.TotalDays)} days; the limit is {options.MaxLifetimeDays}.");
                }
            }
        }

        return new CookieAuditReport(violations, checkedCount);
    }

    internal static bool IsSessionName(string name, IEnumerable<string> fragments) =>
        fragments.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase));

    internal static bool IsIgnored(string name, IEnumerable<string> patterns) =>
        patterns.Any(p => p.EndsWith('*')
            ? name.StartsWith(p[..^1], StringComparison.Ordinal)
            : string.Equals(name, p, StringComparison.Ordinal));
}
