namespace TNagy.Webwright;

/// <summary>Bytes an origin stores and may store.</summary>
/// <param name="Usage">Bytes in use.</param>
/// <param name="Quota">Bytes the origin may use.</param>
/// <param name="IsQuotaOverridden">The quota was set with <see cref="SiteStorage.SetQuotaAsync"/>.</param>
/// <param name="UsageByType">Usage per storage type, such as "indexeddb" or "cache_storage".</param>
public sealed record StorageUsage(long Usage, long Quota, bool IsQuotaOverridden, IReadOnlyDictionary<string, long> UsageByType);

/// <summary>
/// The storage of an origin as a whole: how much it takes, how much it may take, and clearing it. The origin is the
/// page's unless one is given.
/// </summary>
public sealed class SiteStorage
{
    private readonly Page _page;

    internal SiteStorage(Page page) => _page = page;

    /// <summary>Current usage and quota.</summary>
    public async Task<StorageUsage> UsageAsync(string? origin = null, CancellationToken cancellationToken = default)
    {
        var result = await _page.Session.SendAsync(
            "Storage.getUsageAndQuota", new { origin = origin ?? _page.Origin() }, cancellationToken).ConfigureAwait(false);
        return new StorageUsage(
            (long)result.GetProperty("usage").GetDouble(),
            (long)result.GetProperty("quota").GetDouble(),
            result.GetProperty("overrideActive").GetBoolean(),
            result.GetProperty("usageBreakdown").EnumerateArray()
                .Where(b => b.GetProperty("usage").GetDouble() > 0)
                .ToDictionary(b => b.GetProperty("storageType").GetString()!, b => (long)b.GetProperty("usage").GetDouble()));
    }

    /// <summary>
    /// Limits the origin to <paramref name="bytes"/>, to test how a site copes with a full disk. Null restores the
    /// browser's own quota. The limit lasts as long as this page.
    /// </summary>
    public async Task SetQuotaAsync(long? bytes, string? origin = null, CancellationToken cancellationToken = default)
    {
        if (bytes is { } size)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(size, nameof(bytes));
        }

        await _page.Session.SendAsync(
            "Storage.overrideQuotaForOrigin", new { origin = origin ?? _page.Origin(), quotaSize = bytes }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Clears all site data of the origin: cookies, localStorage, IndexedDB, Cache Storage, service workers and the
    /// rest, and the page's sessionStorage when it shows that origin. In a persistent or connected browser this is
    /// the data of the profile in use.
    /// </summary>
    public async Task ClearAsync(string? origin = null, CancellationToken cancellationToken = default)
    {
        origin = (origin ?? _page.Origin()).TrimEnd('/');
        await _page.Session.SendAsync(
            "Storage.clearDataForOrigin", new { origin, storageTypes = "all" }, cancellationToken).ConfigureAwait(false);

        // Session storage belongs to the tab and is not part of the above.
        await _page.EvaluateAsync<bool>(
            $"(() => {{ if (location.origin !== {System.Text.Json.JsonSerializer.Serialize(origin)}) return false; sessionStorage.clear(); return true; }})()",
            cancellationToken).ConfigureAwait(false);
    }
}
