namespace TNagy.Webwright;

/// <summary>Decides which cookies a request to a URL would carry. Used to filter cookies by URL.</summary>
public static class CookieMatcher
{
    /// <summary>True when <paramref name="cookie"/> would be sent to <paramref name="url"/>.</summary>
    public static bool Matches(Cookie cookie, Uri url)
    {
        ArgumentNullException.ThrowIfNull(cookie);
        ArgumentNullException.ThrowIfNull(url);

        if (cookie.Secure == true && url.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        var domain = (cookie.Domain ?? string.Empty).TrimStart('.');
        if (domain.Length == 0)
        {
            return false;
        }

        var host = url.Host;
        if (!string.Equals(host, domain, StringComparison.OrdinalIgnoreCase)
            && !host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var path = string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path;
        return url.AbsolutePath.StartsWith(path, StringComparison.Ordinal);
    }
}
