using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>A response stored in a cache, by the request it answers.</summary>
public sealed record CacheEntry(
    string Url,
    string Method,
    int Status,
    string StatusText,
    IReadOnlyDictionary<string, string> RequestHeaders,
    IReadOnlyDictionary<string, string> ResponseHeaders);

/// <summary>
/// Inspects and clears the Cache Storage (<c>window.caches</c>) of the page's origin. The page must have loaded an
/// http(s) URL.
/// </summary>
public sealed class CacheStorage
{
    private readonly Page _page;

    internal CacheStorage(Page page) => _page = page;

    /// <summary>Names of the origin's caches.</summary>
    public async Task<IReadOnlyList<string>> NamesAsync(CancellationToken cancellationToken = default) =>
        (await CachesAsync(cancellationToken).ConfigureAwait(false)).Select(c => c.Name).ToArray();

    /// <summary>The entries of a cache. Empty when there is no such cache.</summary>
    public async Task<IReadOnlyList<CacheEntry>> EntriesAsync(string cacheName, CancellationToken cancellationToken = default)
    {
        if (await FindAsync(cacheName, cancellationToken).ConfigureAwait(false) is not { } cacheId)
        {
            return [];
        }

        var entries = new List<CacheEntry>();
        while (true)
        {
            var result = await _page.Session.SendAsync(
                "CacheStorage.requestEntries", new { cacheId, skipCount = entries.Count, pageSize = 100 }, cancellationToken).ConfigureAwait(false);
            var page = result.GetProperty("cacheDataEntries");
            foreach (var entry in page.EnumerateArray())
            {
                entries.Add(new CacheEntry(
                    entry.GetProperty("requestURL").GetString()!,
                    entry.GetProperty("requestMethod").GetString()!,
                    entry.GetProperty("responseStatus").GetInt32(),
                    entry.GetProperty("responseStatusText").GetString() ?? string.Empty,
                    Headers(entry.GetProperty("requestHeaders")),
                    Headers(entry.GetProperty("responseHeaders"))));
            }

            if (page.GetArrayLength() == 0 || entries.Count >= result.GetProperty("returnCount").GetDouble())
            {
                return entries;
            }
        }
    }

    /// <summary>The response body stored for <paramref name="url"/> in a cache.</summary>
    public async Task<byte[]> BodyAsync(string cacheName, string url, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        var cacheId = await FindAsync(cacheName, cancellationToken).ConfigureAwait(false)
            ?? throw new WebwrightException($"There is no cache named \"{cacheName}\".");
        var entry = (await EntriesAsync(cacheName, cancellationToken).ConfigureAwait(false)).FirstOrDefault(e => e.Url == url)
            ?? throw new WebwrightException($"The cache \"{cacheName}\" has no entry for \"{url}\".");
        var result = await _page.Session.SendAsync(
            "CacheStorage.requestCachedResponse",
            new { cacheId, requestURL = url, requestHeaders = entry.RequestHeaders.Select(h => new { name = h.Key, value = h.Value }) },
            cancellationToken).ConfigureAwait(false);
        return result.GetProperty("response").GetProperty("body").GetBytesFromBase64();
    }

    /// <summary>Deletes one entry of a cache.</summary>
    public async Task DeleteEntryAsync(string cacheName, string url, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        if (await FindAsync(cacheName, cancellationToken).ConfigureAwait(false) is { } cacheId)
        {
            await _page.Session.SendAsync("CacheStorage.deleteEntry", new { cacheId, request = url }, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Deletes a cache. Does nothing when there is no such cache.</summary>
    public async Task DeleteAsync(string cacheName, CancellationToken cancellationToken = default)
    {
        if (await FindAsync(cacheName, cancellationToken).ConfigureAwait(false) is { } cacheId)
        {
            await _page.Session.SendAsync("CacheStorage.deleteCache", new { cacheId }, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<string?> FindAsync(string cacheName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cacheName);
        return (await CachesAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(c => c.Name == cacheName).Id;
    }

    private async Task<List<(string Name, string? Id)>> CachesAsync(CancellationToken cancellationToken)
    {
        var result = await _page.Session.SendAsync(
            "CacheStorage.requestCacheNames", new { securityOrigin = _page.Origin() }, cancellationToken).ConfigureAwait(false);
        return result.GetProperty("caches").EnumerateArray()
            .Select(c => (c.GetProperty("cacheName").GetString()!, c.GetProperty("cacheId").GetString()))
            .ToList();
    }

    private static Dictionary<string, string> Headers(JsonElement headers)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in headers.EnumerateArray())
        {
            result[header.GetProperty("name").GetString()!] = header.GetProperty("value").GetString()!;
        }

        return result;
    }
}
