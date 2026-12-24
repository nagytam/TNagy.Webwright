using System.Text.Json;
using Sharpwright.Internal;
using Sharpwright.Internal.Cdp;

namespace Sharpwright;

/// <summary>An isolated browsing session inside a <see cref="Browser"/>: its own cookies, storage and pages.</summary>
public sealed class BrowserContext : IAsyncDisposable
{
    private readonly List<Page> _pages = new();
    private readonly BrowserNewContextOptions _options;
    private int _closed;

    internal BrowserContext(Browser browser, string id, BrowserNewContextOptions options)
    {
        Browser = browser;
        Id = id;
        _options = options;
    }

    public Browser Browser { get; }

    internal string Id { get; }

    /// <summary>Default timeout in milliseconds for actions and navigations in pages of this context.</summary>
    public double DefaultTimeout { get; private set; } = 30_000;

    public IReadOnlyList<Page> Pages
    {
        get
        {
            lock (_pages)
            {
                return _pages.ToArray();
            }
        }
    }

    public void SetDefaultTimeout(double milliseconds) => DefaultTimeout = milliseconds;

    /// <summary>Opens a new page (tab) in this context.</summary>
    public async Task<Page> NewPageAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _closed) == 1)
        {
            throw new TargetClosedException("Cannot create a page: the context is closed.");
        }

        var connection = Browser.Connection;
        var created = await connection.SendAsync(
            "Target.createTarget",
            new { url = "about:blank", browserContextId = Id },
            null,
            cancellationToken).ConfigureAwait(false);
        var targetId = created.GetProperty("targetId").GetString()!;

        var attached = await connection.SendAsync(
            "Target.attachToTarget", new { targetId, flatten = true }, null, cancellationToken).ConfigureAwait(false);
        var sessionId = attached.GetProperty("sessionId").GetString()!;

        var page = new Page(this, new CdpSession(connection, sessionId), targetId);
        lock (_pages)
        {
            _pages.Add(page);
        }

        page.Closed += () =>
        {
            lock (_pages)
            {
                _pages.Remove(page);
            }
        };

        try
        {
            await page.InitializeAsync(_options, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await page.CloseAsync().ConfigureAwait(false);
            throw;
        }

        return page;
    }

    /// <summary>Adds cookies to the context.</summary>
    public Task AddCookiesAsync(IEnumerable<Cookie> cookies, CancellationToken cancellationToken = default) =>
        Browser.Connection.SendAsync(
            "Storage.setCookies",
            new { cookies = cookies.ToArray(), browserContextId = Id },
            null,
            cancellationToken);

    /// <summary>Returns every cookie stored in the context.</summary>
    public async Task<IReadOnlyList<Cookie>> CookiesAsync(CancellationToken cancellationToken = default)
    {
        var response = await Browser.Connection.SendAsync(
            "Storage.getCookies", new { browserContextId = Id }, null, cancellationToken).ConfigureAwait(false);
        return response.GetProperty("cookies").Deserialize<List<Cookie>>(Json.Options) ?? new List<Cookie>();
    }

    /// <summary>
    /// Grants browser permissions for this context, such as "geolocation", "accelerometer" or "notifications".
    /// With <paramref name="origin"/> the grant applies to that origin only; otherwise it applies to every origin.
    /// </summary>
    public Task GrantPermissionsAsync(IEnumerable<string> permissions, string? origin = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return Browser.Connection.SendAsync(
            "Browser.grantPermissions",
            new { permissions = permissions.ToArray(), origin, browserContextId = Id },
            null,
            cancellationToken);
    }

    public Task ClearCookiesAsync(CancellationToken cancellationToken = default) =>
        Browser.Connection.SendAsync("Storage.clearCookies", new { browserContextId = Id }, null, cancellationToken);

    /// <summary>Closes the context and every page in it.</summary>
    public async Task CloseAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1)
        {
            return;
        }

        try
        {
            if (Browser.IsConnected)
            {
                await Browser.Connection.SendAsync("Target.disposeBrowserContext", new { browserContextId = Id }, null).ConfigureAwait(false);
            }
        }
        catch (SharpwrightException)
        {
            // Already disposed by the browser; nothing else to clean up.
        }

        MarkClosed();
        Browser.RemoveContext(this);
    }

    public ValueTask DisposeAsync() => new(CloseAsync());

    internal void MarkClosed()
    {
        Volatile.Write(ref _closed, 1);
        Page[] pages;
        lock (_pages)
        {
            pages = _pages.ToArray();
        }

        foreach (var page in pages)
        {
            page.MarkClosed();
        }
    }
}
