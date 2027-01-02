using System.Text.RegularExpressions;

namespace TNagy.Webwright;

/// <summary>The kind of a resource, for budgets.</summary>
public enum ResourceKind
{
    Script,
    Stylesheet,
    Image,
    Font,
    Media,
    Other,
}

/// <summary>A request that failed or got an HTTP error status.</summary>
/// <param name="Url">The request URL.</param>
/// <param name="ResourceType">The kind of resource the browser reported, such as Script or Image.</param>
/// <param name="Status">The HTTP status, or null when no response arrived.</param>
/// <param name="Failure">The network error, such as net::ERR_NAME_NOT_RESOLVED, or null.</param>
public sealed record BrokenResource(string Url, string ResourceType, int? Status, string? Failure)
{
    public override string ToString() => $"{Status?.ToString() ?? Failure} {ResourceType} {Url}";
}

/// <summary>The result of <see cref="ResourceAudit.BrokenAsync"/>.</summary>
public sealed record BrokenResourceReport(IReadOnlyList<BrokenResource> Resources)
{
    public bool Passed => Resources.Count == 0;

    public override string ToString() => Passed
        ? "No broken resources."
        : string.Join(Environment.NewLine, Resources.Select(r => r.ToString()));
}

/// <summary>A resource that was transferred, with the bytes that came over the network for it.</summary>
public sealed record ObservedResource(string Url, ResourceKind Kind, long TransferBytes);

/// <summary>
/// Limits on what a page loads. Only the limits that are set are checked. Byte counts are the response's encoded body
/// and headers as the network reported them; a cached response counts as 0.
/// </summary>
public sealed class ResourceBudget
{
    /// <summary>The largest total of bytes transferred.</summary>
    public long? MaxTotalBytes { get; init; }

    /// <summary>The largest number of requests.</summary>
    public int? MaxRequests { get; init; }

    /// <summary>The largest total of bytes transferred from hosts other than the site's own.</summary>
    public long? MaxThirdPartyBytes { get; init; }

    /// <summary>The largest number of bytes per kind of resource, such as <see cref="ResourceKind.Script"/>.</summary>
    public IReadOnlyDictionary<ResourceKind, long> MaxBytesByKind { get; init; } = new Dictionary<ResourceKind, long>();

    /// <summary>
    /// The site's host, used to tell first-party from third-party requests. An entry also covers its subdomains. When not
    /// set, the host of the page's current URL is used.
    /// </summary>
    public string? SiteHost { get; init; }
}

/// <summary>The result of checking a budget: the violations and the totals measured.</summary>
public sealed record ResourceBudgetReport(
    IReadOnlyList<BudgetViolation> Violations,
    long TotalBytes,
    int Requests,
    long ThirdPartyBytes,
    IReadOnlyDictionary<ResourceKind, long> BytesByKind)
{
    public bool Passed => Violations.Count == 0;

    public override string ToString() => Passed
        ? $"Within budget: {Requests} requests, {TotalBytes} bytes ({ThirdPartyBytes} from third parties)."
        : string.Join(Environment.NewLine, Violations.Select(v => v.ToString()));
}

/// <summary>Checks a set of observed resources against a <see cref="ResourceBudget"/>. Pure; no browser needed.</summary>
public static class ResourceBudgetAudit
{
    public static ResourceBudgetReport Evaluate(IEnumerable<ObservedResource> resources, string siteHost, ResourceBudget budget)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentException.ThrowIfNullOrEmpty(siteHost);
        ArgumentNullException.ThrowIfNull(budget);

        var list = resources.ToList();
        var total = list.Sum(r => r.TransferBytes);
        var thirdParty = list.Where(r => !IsFirstParty(r.Url, siteHost)).Sum(r => r.TransferBytes);
        var byKind = Enum.GetValues<ResourceKind>().ToDictionary(
            k => k,
            k => list.Where(r => r.Kind == k).Sum(r => r.TransferBytes));

        var violations = new List<BudgetViolation>();
        if (budget.MaxTotalBytes is { } maxTotal && total > maxTotal)
        {
            violations.Add(new BudgetViolation("TotalBytes", maxTotal, total));
        }

        if (budget.MaxRequests is { } maxRequests && list.Count > maxRequests)
        {
            violations.Add(new BudgetViolation("Requests", maxRequests, list.Count));
        }

        if (budget.MaxThirdPartyBytes is { } maxThirdParty && thirdParty > maxThirdParty)
        {
            violations.Add(new BudgetViolation("ThirdPartyBytes", maxThirdParty, thirdParty));
        }

        foreach (var (kind, limit) in budget.MaxBytesByKind)
        {
            if (byKind[kind] > limit)
            {
                violations.Add(new BudgetViolation($"{kind}Bytes", limit, byKind[kind]));
            }
        }

        return new ResourceBudgetReport(violations, total, list.Count, thirdParty, byKind);
    }

    /// <summary>True when <paramref name="url"/> is on <paramref name="siteHost"/> or one of its subdomains.</summary>
    internal static bool IsFirstParty(string url, string siteHost)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        var site = siteHost.Trim().TrimEnd('.').ToLowerInvariant();
        return host == site || host.EndsWith("." + site, StringComparison.Ordinal);
    }

    internal static ResourceKind KindOf(string resourceType) => resourceType.ToLowerInvariant() switch
    {
        "script" => ResourceKind.Script,
        "stylesheet" => ResourceKind.Stylesheet,
        "image" => ResourceKind.Image,
        "font" => ResourceKind.Font,
        "media" => ResourceKind.Media,
        _ => ResourceKind.Other,
    };
}

/// <summary>Broken requests and resource budgets of the page, from the requests it has made.</summary>
public sealed class ResourceAudit
{
    private readonly Page _page;
    private readonly object _sync = new();
    private HashSet<Request>? _mark;

    internal ResourceAudit(Page page) => _page = page;

    /// <summary>
    /// Starts counting from now: requests made before this call are left out of <see cref="BrokenAsync"/> and
    /// <see cref="BudgetAsync"/>. Without it, every request the page has kept is counted.
    /// </summary>
    public async Task MarkAsync(CancellationToken cancellationToken = default)
    {
        var requests = await _page.RequestsAsync(cancellationToken).ConfigureAwait(false);
        lock (_sync)
        {
            _mark = new HashSet<Request>(requests, ReferenceEqualityComparer.Instance);
        }
    }

    /// <summary>
    /// The requests that failed at the network level or got an HTTP error status (400 and above). Requests whose URL
    /// matches <paramref name="ignore"/> are left out.
    /// </summary>
    public async Task<BrokenResourceReport> BrokenAsync(Regex? ignore = null, CancellationToken cancellationToken = default)
    {
        var broken = (await InScopeAsync(cancellationToken).ConfigureAwait(false))
            .Where(r => (r.Failure is not null || r.Response is { Status: >= 400 }) && !(ignore?.IsMatch(r.Url) ?? false))
            .Select(r => new BrokenResource(r.Url, r.ResourceType, r.Response?.Status, r.Failure))
            .ToList();
        return new BrokenResourceReport(broken);
    }

    /// <summary>Measures the bytes each request transferred and checks them against <paramref name="budget"/>.</summary>
    public async Task<ResourceBudgetReport> BudgetAsync(ResourceBudget budget, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(budget);
        var siteHost = budget.SiteHost ?? HostOf(_page.Url)
            ?? throw new WebwrightException("The page has no host to compare against; set ResourceBudget.SiteHost.");

        var observed = new List<ObservedResource>();
        foreach (var request in await InScopeAsync(cancellationToken).ConfigureAwait(false))
        {
            if (request.Response is null)
            {
                continue;
            }

            long bytes = 0;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var sizes = await request.SizesAsync(timeout.Token).ConfigureAwait(false);
                bytes = sizes.ResponseBodySize + sizes.ResponseHeadersSize;
            }
            catch (WebwrightException)
            {
                // The request has no measurable size (for example it was cancelled); it counts as 0 bytes.
            }

            observed.Add(new ObservedResource(request.Url, ResourceBudgetAudit.KindOf(request.ResourceType), bytes));
        }

        return ResourceBudgetAudit.Evaluate(observed, siteHost, budget);
    }

    private async Task<IReadOnlyList<Request>> InScopeAsync(CancellationToken cancellationToken)
    {
        var requests = await _page.RequestsAsync(cancellationToken).ConfigureAwait(false);
        HashSet<Request>? mark;
        lock (_sync)
        {
            mark = _mark;
        }

        return mark is null ? requests : requests.Where(r => !mark.Contains(r)).ToList();
    }

    private static string? HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri.Host : null;
}
