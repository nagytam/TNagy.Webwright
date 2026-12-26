using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>An isolated browsing session inside a <see cref="Browser"/>: its own cookies, storage and pages.</summary>
public sealed partial class BrowserContext : IBrowserContext
{
    private readonly List<Page> _pages = new();
    private readonly BrowserNewContextOptions _options;
    private int _closed;
    private Clock? _clock;
    private ContextTracing? _tracing;

    internal BrowserContext(Browser browser, string? id, BrowserNewContextOptions options)
    {
        Browser = browser;
        Id = id;
        _options = options;
        InitializeEmulation();
    }

    /// <summary>The browser the context belongs to.</summary>
    public Browser Browser { get; }

    /// <summary>Controls the time the context's pages see.</summary>
    public Clock Clock => _clock ?? Interlocked.CompareExchange(ref _clock, new Clock(this), null) ?? _clock;

    /// <summary>Records traces of the context's pages with a self-contained viewer.</summary>
    public ContextTracing Tracing => _tracing ?? Interlocked.CompareExchange(ref _tracing, new ContextTracing(this), null) ?? _tracing;

    /// <summary>Null for the browser's default context, which persistent and connected browsers have.</summary>
    internal string? Id { get; }

    /// <summary>Ids of the extensions loaded through <see cref="BrowserTypeLaunchPersistentContextOptions.Extensions"/>.</summary>
    public IReadOnlyList<string> ExtensionIds { get; internal set; } = [];

    /// <summary>Default timeout in milliseconds for actions and navigations in pages of this context.</summary>
    public double DefaultTimeout { get; private set; } = 30_000;

    /// <summary>The open pages, popups included.</summary>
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

    /// <summary>Sets <see cref="DefaultTimeout"/>, in milliseconds.</summary>
    public void SetDefaultTimeout(double milliseconds) => DefaultTimeout = milliseconds;

    /// <summary>Navigation timeout set with <see cref="SetDefaultNavigationTimeout"/>, or null when none is set.</summary>
    internal double? DefaultNavigationTimeout { get; private set; }

    /// <summary>
    /// Sets the timeout for navigations in every page of the context, in milliseconds. A page's own
    /// <see cref="Page.SetDefaultNavigationTimeout"/> takes precedence over it.
    /// </summary>
    public void SetDefaultNavigationTimeout(double milliseconds) => DefaultNavigationTimeout = milliseconds;

    /// <summary>True once the context has been closed.</summary>
    public bool IsClosed => Volatile.Read(ref _closed) == 1;

    /// <summary>Opens a new page (tab) in this context.</summary>
    public async Task<Page> NewPageAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _closed) == 1)
        {
            throw new TargetClosedException("Cannot create a page: the context is closed.");
        }

        var created = await Browser.Connection.SendAsync(
            "Target.createTarget",
            new { url = "about:blank", browserContextId = Id },
            null,
            cancellationToken).ConfigureAwait(false);

        // The browser attaches to the new target by itself; see Browser.Targets.cs.
        var targetId = created.GetProperty("targetId").GetString()!;
        try
        {
            return await PageFor(targetId).Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebwrightException or TimeoutException)
        {
            await CloseTargetAsync(targetId).ConfigureAwait(false);
            throw;
        }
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
    /// Grants browser permissions for this context, such as "geolocation", "accelerometer", "notifications", "camera" or "microphone".
    /// With <paramref name="origin"/> the grant applies to that origin only; otherwise it applies to every origin.
    /// </summary>
    public Task GrantPermissionsAsync(IEnumerable<string> permissions, string? origin = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return Browser.Connection.SendAsync(
            "Browser.grantPermissions",
            new
            {
                // The protocol has its own names for these two.
                permissions = permissions.Select(p => p switch { "camera" => "videoCapture", "microphone" => "audioCapture", _ => p }).ToArray(),
                origin,
                browserContextId = Id,
            },
            null,
            cancellationToken);
    }

    /// <summary>Deletes every cookie of the context.</summary>
    public Task ClearCookiesAsync(CancellationToken cancellationToken = default) =>
        Browser.Connection.SendAsync("Storage.clearCookies", new { browserContextId = Id }, null, cancellationToken);

    /// <summary>
    /// Closes the context and every page in it. Closing a persistent context closes its browser. The default context
    /// of a browser reached with <see cref="BrowserType.ConnectOverCDPAsync"/> is left open; only a HAR recording ends.
    /// </summary>
    /// <summary>Raised once when the context closes.</summary>
    public event EventHandler<BrowserContext>? Close;

    /// <summary>Raised for each console message of any page of the context. The page is in <see cref="ConsoleMessage.Page"/>.</summary>
    public event EventHandler<ConsoleMessage>? Console;

    /// <summary>Forwards a console message of one of the context's pages.</summary>
    internal void OnPageConsole(ConsoleMessage message) =>
        Events.Post(() => EventWaiter.RaiseEvent(Console, this, message));

    public async Task CloseAsync()
    {
        if (Id is null)
        {
            if (Browser.IsPersistent)
            {
                await Browser.CloseAsync().ConfigureAwait(false);
            }
            else if (Volatile.Read(ref _closed) == 0)
            {
                await StopHarAsync().ConfigureAwait(false);
            }

            return;
        }

        // Before the pages go away, while response bodies can still be read.
        Exception? harFailure = null;
        if (Volatile.Read(ref _closed) == 0)
        {
            try
            {
                await StopHarAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                harFailure = ex;
            }
        }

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
        catch (WebwrightException)
        {
            // Already disposed by the browser; nothing else to clean up.
        }

        MarkClosed();
        Browser.RemoveContext(this);
        await FinishVideosAsync().ConfigureAwait(false);
        await DisposeApiRequestAsync().ConfigureAwait(false);
        EventWaiter.RaiseEvent(Close, this, this);

        if (harFailure is not null)
        {
            throw new WebwrightException($"The context closed, but its HAR could not be written: {harFailure.Message}", harFailure);
        }
    }

    /// <summary>Like <see cref="CloseAsync"/>.</summary>
    public ValueTask DisposeAsync() => new(CloseAsync());

    internal ValueTask DisposeApiRequestAsync() => _apiRequest?.DisposeAsync() ?? ValueTask.CompletedTask;

    internal void MarkClosed()
    {
        Volatile.Write(ref _closed, 1);
        CloseTargets();
        CloseDownloads();
    }
}
