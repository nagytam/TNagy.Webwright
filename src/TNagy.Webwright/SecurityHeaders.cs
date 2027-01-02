namespace TNagy.Webwright;

/// <summary>
/// Which response headers <see cref="SecurityHeaderAudit"/> requires. Headers that are off by default are recommended
/// but not required by most sites.
/// </summary>
public sealed class SecurityHeaderOptions
{
    /// <summary>Strict-Transport-Security on HTTPS responses.</summary>
    public bool StrictTransportSecurity { get; init; } = true;

    /// <summary>The smallest <c>max-age</c> accepted for Strict-Transport-Security. The default is 180 days.</summary>
    public long MinHstsMaxAgeSeconds { get; init; } = 15_552_000;

    /// <summary>Content-Security-Policy, without <c>unsafe-inline</c> or <c>unsafe-eval</c> in script sources.</summary>
    public bool ContentSecurityPolicy { get; init; } = true;

    /// <summary>X-Content-Type-Options set to <c>nosniff</c>.</summary>
    public bool ContentTypeOptions { get; init; } = true;

    /// <summary>Protection against framing: X-Frame-Options set to DENY or SAMEORIGIN, or <c>frame-ancestors</c> in the CSP.</summary>
    public bool ClickjackingProtection { get; init; } = true;

    /// <summary>Referrer-Policy, other than <c>unsafe-url</c>.</summary>
    public bool ReferrerPolicy { get; init; } = true;

    /// <summary>Permissions-Policy. Off by default because not every site needs to restrict browser features.</summary>
    public bool PermissionsPolicy { get; init; }

    /// <summary>Cross-Origin-Opener-Policy set to <c>same-origin</c> or <c>same-origin-allow-popups</c>. Off by default.</summary>
    public bool CrossOriginOpenerPolicy { get; init; }

    /// <summary>No X-Powered-By header, and no version number in the Server header.</summary>
    public bool InformationDisclosure { get; init; } = true;
}

/// <summary>One header that is missing or set to a weak value.</summary>
public sealed record SecurityHeaderFinding(string Header, string Message);

/// <summary>The result of checking a response's headers.</summary>
public sealed record SecurityHeaderReport(string Url, IReadOnlyList<SecurityHeaderFinding> Findings)
{
    public bool Passed => Findings.Count == 0;

    public override string ToString() => Passed
        ? $"No header problems on {Url}."
        : string.Join(Environment.NewLine, Findings.Select(f => $"{f.Header}: {f.Message}"));
}

/// <summary>Checks the security headers of a response. Header names are matched without regard to case.</summary>
public static class SecurityHeaderAudit
{
    /// <summary>Checks the headers of one response to <paramref name="url"/>.</summary>
    public static SecurityHeaderReport Evaluate(string url, IReadOnlyDictionary<string, string> headers, SecurityHeaderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(headers);
        options ??= new SecurityHeaderOptions();

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in headers)
        {
            map[name] = value;
        }

        var findings = new List<SecurityHeaderFinding>();
        void Add(string header, string message) => findings.Add(new SecurityHeaderFinding(header, message));
        string? Get(string name) => map.TryGetValue(name, out var value) ? value : null;

        var isHttps = Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https";

        if (options.StrictTransportSecurity && isHttps)
        {
            const string name = "Strict-Transport-Security";
            if (Get(name) is not { } hsts)
            {
                Add(name, "Missing. Browsers that reach this HTTPS site can still be sent to HTTP first.");
            }
            else
            {
                var maxAge = Directive(hsts, "max-age");
                if (!long.TryParse(maxAge, out var seconds) || seconds < options.MinHstsMaxAgeSeconds)
                {
                    Add(name, $"max-age is {maxAge ?? "absent"}; at least {options.MinHstsMaxAgeSeconds} seconds is expected.");
                }
            }
        }

        var csp = Get("Content-Security-Policy");
        if (options.ContentSecurityPolicy)
        {
            if (csp is null)
            {
                Add("Content-Security-Policy", "Missing. Nothing limits which scripts and resources the page may load.");
            }
            else
            {
                var scripts = Directive(csp, "script-src") ?? Directive(csp, "default-src");
                if (scripts is null)
                {
                    Add("Content-Security-Policy", "Has neither script-src nor default-src, so scripts are not restricted.");
                }
                else
                {
                    var tokens = scripts.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    // A nonce or hash makes browsers ignore 'unsafe-inline', so only a bare 'unsafe-inline' is reported.
                    var hasNonceOrHash = tokens.Any(t => t.StartsWith("'nonce-", StringComparison.Ordinal) || t.StartsWith("'sha", StringComparison.Ordinal));
                    if (tokens.Contains("'unsafe-inline'", StringComparer.OrdinalIgnoreCase) && !hasNonceOrHash)
                    {
                        Add("Content-Security-Policy", "script-src allows 'unsafe-inline' without a nonce or hash.");
                    }

                    if (tokens.Contains("'unsafe-eval'", StringComparer.OrdinalIgnoreCase))
                    {
                        Add("Content-Security-Policy", "script-src allows 'unsafe-eval'.");
                    }
                }
            }
        }

        if (options.ContentTypeOptions && !string.Equals(Get("X-Content-Type-Options")?.Trim(), "nosniff", StringComparison.OrdinalIgnoreCase))
        {
            Add("X-Content-Type-Options", Get("X-Content-Type-Options") is null
                ? "Missing. Browsers may guess a file's type from its content."
                : "Must be nosniff.");
        }

        if (options.ClickjackingProtection)
        {
            var frameOptions = Get("X-Frame-Options")?.Trim();
            var frameAncestors = csp is null ? null : Directive(csp, "frame-ancestors");
            var framingOk = frameAncestors is not null
                || string.Equals(frameOptions, "DENY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(frameOptions, "SAMEORIGIN", StringComparison.OrdinalIgnoreCase);
            if (!framingOk)
            {
                Add("X-Frame-Options", frameOptions is null
                    ? "Missing, and the CSP has no frame-ancestors. The page can be framed by another site."
                    : $"\"{frameOptions}\" does not prevent framing. Use DENY or SAMEORIGIN, or frame-ancestors in the CSP.");
            }
        }

        if (options.ReferrerPolicy)
        {
            var policy = Get("Referrer-Policy");
            if (policy is null)
            {
                Add("Referrer-Policy", "Missing. Full URLs, including their query strings, may be sent to other sites.");
            }
            else if (policy.Split(',').Any(p => string.Equals(p.Trim(), "unsafe-url", StringComparison.OrdinalIgnoreCase)))
            {
                Add("Referrer-Policy", "unsafe-url sends full URLs to every site.");
            }
        }

        if (options.PermissionsPolicy && Get("Permissions-Policy") is null)
        {
            Add("Permissions-Policy", "Missing. Browser features such as camera and geolocation are not restricted.");
        }

        if (options.CrossOriginOpenerPolicy)
        {
            var coop = Get("Cross-Origin-Opener-Policy")?.Trim();
            if (!string.Equals(coop, "same-origin", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(coop, "same-origin-allow-popups", StringComparison.OrdinalIgnoreCase))
            {
                Add("Cross-Origin-Opener-Policy", coop is null ? "Missing." : $"\"{coop}\" does not isolate the page from other windows.");
            }
        }

        if (options.InformationDisclosure)
        {
            if (Get("X-Powered-By") is { } powered)
            {
                Add("X-Powered-By", $"Reveals the server technology (\"{powered}\"). Remove the header.");
            }

            if (Get("Server") is { } server && System.Text.RegularExpressions.Regex.IsMatch(server, @"/\d"))
            {
                Add("Server", $"Reveals the server version (\"{server}\").");
            }
        }

        return new SecurityHeaderReport(url, findings);
    }

    /// <summary>The value of a directive in a <c>name=value; name value</c> list, such as <c>max-age</c> or <c>script-src</c>.</summary>
    private static string? Directive(string header, string name)
    {
        foreach (var part in header.Split(';'))
        {
            var trimmed = part.Trim();
            var separator = trimmed.IndexOfAny([' ', '=']);
            var key = separator < 0 ? trimmed : trimmed[..separator];
            if (!string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (separator < 0)
            {
                return string.Empty;
            }

            var value = trimmed[(separator + 1)..].Trim().TrimStart('=').Trim();
            return value.Length == 0 ? string.Empty : value;
        }

        return null;
    }
}
