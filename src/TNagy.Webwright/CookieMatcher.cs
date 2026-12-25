namespace TNagy.Webwright;

/// <summary>Decides which cookies a request to a URL would carry. Used to filter cookies by URL.</summary>
public static class CookieMatcher
{
    /// <summary>
    /// True when <paramref name="cookie"/> would be sent to <paramref name="url"/>, by the rules of RFC 6265: a domain
    /// with a leading dot covers subdomains and one without it that host only, paths match whole segments, expired
    /// cookies are not sent and secure ones only over HTTPS or to this machine.
    /// </summary>
    public static bool Matches(Cookie cookie, Uri url)
    {
        ArgumentNullException.ThrowIfNull(cookie);
        ArgumentNullException.ThrowIfNull(url);

        if (cookie.Expires is > 0 && cookie.Expires < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        {
            return false;
        }

        // Browsers treat loopback as secure even over http.
        if (cookie.Secure == true && url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeWss && !url.IsLoopback)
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
}
