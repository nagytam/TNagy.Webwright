using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>
/// Access to <c>localStorage</c> or <c>sessionStorage</c> of the page's current origin.
/// Storage is per origin, so the page must have loaded an http(s) URL first; on <c>about:blank</c> the browser refuses access.
/// </summary>
public sealed class WebStorage
{
    private readonly Page _page;
    private readonly string _global;

    internal WebStorage(Page page, string global)
    {
        _page = page;
        _global = global;
    }

    public async Task<string?> GetItemAsync(string key, CancellationToken cancellationToken = default) =>
        await _page.EvaluateAsync<string>($"{_global}.getItem({Literal(key)})", cancellationToken).ConfigureAwait(false);

    public Task SetItemAsync(string key, string value, CancellationToken cancellationToken = default) =>
        _page.EvaluateAsync<bool>($"({_global}.setItem({Literal(key)}, {Literal(value)}), true)", cancellationToken);

    public Task RemoveItemAsync(string key, CancellationToken cancellationToken = default) =>
        _page.EvaluateAsync<bool>($"({_global}.removeItem({Literal(key)}), true)", cancellationToken);

    public Task ClearAsync(CancellationToken cancellationToken = default) =>
        _page.EvaluateAsync<bool>($"({_global}.clear(), true)", cancellationToken);

    public async Task<IReadOnlyList<string>> KeysAsync(CancellationToken cancellationToken = default)
    {
        var keys = await _page.EvaluateAsync<List<string>>(
            $"(() => {{ const out = []; for (let i = 0; i < {_global}.length; i++) out.push({_global}.key(i)); return out; }})()",
            cancellationToken).ConfigureAwait(false);
        return keys ?? new List<string>();
    }

    /// <summary>All entries as a dictionary.</summary>
    public async Task<IReadOnlyDictionary<string, string>> ToDictionaryAsync(CancellationToken cancellationToken = default)
    {
        var entries = await _page.EvaluateAsync<Dictionary<string, string>>(
            $"(() => {{ const out = {{}}; for (let i = 0; i < {_global}.length; i++) {{ const k = {_global}.key(i); out[k] = {_global}.getItem(k); }} return out; }})()",
            cancellationToken).ConfigureAwait(false);
        return entries ?? new Dictionary<string, string>();
    }

    /// <summary>All entries as a list, Playwright's <c>ItemsAsync</c>.</summary>
    public async Task<IReadOnlyList<WebStorageItem>> ItemsAsync(CancellationToken cancellationToken = default)
    {
        var entries = await ToDictionaryAsync(cancellationToken).ConfigureAwait(false);
        return entries.Select(entry => new WebStorageItem(entry.Key, entry.Value)).ToList();
    }

    private static string Literal(string value) => JsonSerializer.Serialize(value);
}

/// <summary>One entry of <c>localStorage</c> or <c>sessionStorage</c>, as <see cref="WebStorage.ItemsAsync"/> returns it.</summary>
public sealed record WebStorageItem(string Name, string Value);
