using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>Saving and restoring cookies and storage.</summary>
public sealed partial class BrowserContext
{
    // The origins that may have storage; the protocol cannot list them.
    private readonly HashSet<string> _origins = new(StringComparer.Ordinal);

    internal void AddStorageOrigin(string? origin)
    {
        if (origin is not null && (origin.StartsWith("http://", StringComparison.Ordinal) || origin.StartsWith("https://", StringComparison.Ordinal)))
        {
            lock (_origins)
            {
                _origins.Add(origin);
            }
        }
    }

    /// <summary>
    /// The cookies of the context and the <c>localStorage</c>, optionally also IndexedDB, of the origins it has
    /// visited. <c>sessionStorage</c> is not included. Storage of origins visited before the library was attached to
    /// a persistent or running browser is not found until they are visited again.
    /// </summary>
    public async Task<string> StorageStateAsync(BrowserContextStorageStateOptions? options = null, CancellationToken cancellationToken = default)
    {
        var state = await CaptureStorageStateAsync(options?.IndexedDB == true, cancellationToken).ConfigureAwait(false);
        if (options?.Path is { } path)
        {
            await state.SaveAsync(path, cancellationToken).ConfigureAwait(false);
        }

        return state.ToJson();
    }

    /// <summary>Replaces the cookies and storage of the context with the ones in a file written by <see cref="StorageStateAsync"/>.</summary>
    public async Task SetStorageStateAsync(string storageStatePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(storageStatePath);
        var state = await StorageState.LoadAsync(storageStatePath, cancellationToken).ConfigureAwait(false);
        await ClearCookiesAsync(cancellationToken).ConfigureAwait(false);
        await RestoreStorageStateAsync(state, cancellationToken).ConfigureAwait(false);
    }

    private async Task<StorageState> CaptureStorageStateAsync(bool indexedDb, CancellationToken cancellationToken)
    {
        var state = new StorageState { Cookies = (await CookiesAsync(cancellationToken).ConfigureAwait(false)).ToList() };
        string[] origins;
        lock (_origins)
        {
            origins = _origins.Order(StringComparer.Ordinal).ToArray();
        }

        await OnOriginsAsync(origins, async (session, origin) =>
        {
            var result = await EvaluateAsync(
                session, $"({StorageStateScript.Collect})({(indexedDb ? "true" : "false")})", cancellationToken).ConfigureAwait(false);
            var saved = result.Deserialize<OriginState>(Json.Options)!;
            saved.Origin = origin;
            if (saved.LocalStorage.Count > 0 || saved.IndexedDb is { Count: > 0 })
            {
                state.Origins.Add(saved);
            }
        }, cancellationToken).ConfigureAwait(false);

        return state;
    }

    internal async Task RestoreStorageStateAsync(StorageState state, CancellationToken cancellationToken)
    {
        if (state.Cookies.Count > 0)
        {
            var cookies = state.Cookies.Select(c => new Cookie
            {
                Name = c.Name,
                Value = c.Value,
                Url = c.Url,
                Domain = c.Domain,
                Path = c.Path,
                Expires = c.Expires is > 0 ? c.Expires : null,
                HttpOnly = c.HttpOnly,
                Secure = c.Secure,
                SameSite = c.SameSite,
            });
            await AddCookiesAsync(cookies, cancellationToken).ConfigureAwait(false);
        }

        var origins = state.Origins.ToDictionary(o => o.Origin.TrimEnd('/'), StringComparer.Ordinal);
        foreach (var origin in origins.Keys)
        {
            AddStorageOrigin(origin);
        }

        var stored = origins.Keys.Where(o => origins[o].LocalStorage.Count > 0 || origins[o].IndexedDb is { Count: > 0 }).ToArray();
        await OnOriginsAsync(stored, async (session, origin) =>
        {
            var data = JsonSerializer.Serialize(origins[origin], Json.Options);
            await EvaluateAsync(session, $"({StorageStateScript.Restore})({data})", cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<JsonElement> EvaluateAsync(CdpSession session, string expression, CancellationToken cancellationToken)
    {
        var response = await session.SendAsync(
            "Runtime.evaluate", new { expression, returnByValue = true, awaitPromise = true }, cancellationToken).ConfigureAwait(false);
        if (response.TryGetProperty("exceptionDetails", out var details))
        {
            throw new EvaluationException(TNagy.Webwright.Page.DescribeException(details));
        }

        return response.GetProperty("result").TryGetProperty("value", out var value) ? value.Clone() : default;
    }

    /// <summary>
    /// Runs <paramref name="visit"/> in an empty document of each origin, in a tab that is not one of the context's
    /// pages. The documents are made up here, so nothing is requested from the servers.
    /// </summary>
    private async Task OnOriginsAsync(IReadOnlyList<string> origins, Func<CdpSession, string, Task> visit, CancellationToken cancellationToken)
    {
        if (origins.Count == 0)
        {
            return;
        }

        var (targetId, session) = await Browser.CreateHiddenPageAsync(Id, cancellationToken).ConfigureAwait(false);
        TaskCompletionSource? loaded = null;
        void OnEvent(string method, JsonElement parameters)
        {
            if (method == "Fetch.requestPaused")
            {
                _ = Ignore(session.SendAsync("Fetch.fulfillRequest", new
                {
                    requestId = parameters.GetProperty("requestId").GetString(),
                    responseCode = 200,
                    responseHeaders = new[] { new { name = "Content-Type", value = "text/html" } },
                    body = Convert.ToBase64String("<!DOCTYPE html>"u8),
                }, cancellationToken));
            }
            else if (method == "Page.loadEventFired")
            {
                loaded?.TrySetResult();
            }
        }

        session.EventReceived += OnEvent;
        try
        {
            await Task.WhenAll(
                session.SendAsync("Page.enable", null, cancellationToken),
                session.SendAsync("Network.enable", null, cancellationToken),
                session.SendAsync("Network.setBypassServiceWorker", new { bypass = true }, cancellationToken),
                session.SendAsync("Fetch.enable", new { patterns = new[] { new { urlPattern = "*" } } }, cancellationToken),
                session.SendAsync("Runtime.runIfWaitingForDebugger", null, cancellationToken)).ConfigureAwait(false);
            foreach (var origin in origins)
            {
                loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                await session.SendAsync("Page.navigate", new { url = origin + "/" }, cancellationToken).ConfigureAwait(false);
                await loaded.Task.WaitAsync(TimeSpan.FromMilliseconds(DefaultTimeout), cancellationToken).ConfigureAwait(false);
                await visit(session, origin).ConfigureAwait(false);
            }
        }
        finally
        {
            session.EventReceived -= OnEvent;
            await Browser.CloseHiddenPageAsync(targetId, session).ConfigureAwait(false);
        }
    }
}
