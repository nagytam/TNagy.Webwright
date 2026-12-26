using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>A running browser instance. Create isolated <see cref="BrowserContext"/>s from it.</summary>
public sealed partial class Browser : IBrowser
{
    private readonly List<BrowserContext> _contexts = new();
    // Null when connected to a browser that someone else started.
    private readonly ChromeProcess? _process;
    private readonly bool _ownsUserDataDir;
    private string? _defaultContextId;
    private int _closed;
    private int _closeStarted;
    private int _disconnectedRaised;

    internal Browser(CdpConnection connection, ChromeProcess? process, bool ownsUserDataDir)
    {
        Connection = connection;
        _process = process;
        _ownsUserDataDir = ownsUserDataDir;
        connection.Closed += OnConnectionClosed;
        if (process is not null && ownsUserDataDir)
        {
            AppDomain.CurrentDomain.ProcessExit += OnHostExit;
        }
    }

    /// <summary>The profile of a launched browser.</summary>
    internal string? UserDataDirectory => _process?.UserDataDir;

    /// <summary>The proxy the browser was launched with.</summary>
    internal ProxySettings? Proxy { get; init; }

    /// <summary>The delay after each locator action, in milliseconds; zero for none.</summary>
    internal double SlowMo { get; init; }

    /// <summary>The locator settings of the <see cref="Playwright"/> instance that launched this browser.</summary>
    internal Selectors Selectors { get; init; } = new();

    internal Task SlowMoAsync(CancellationToken cancellationToken) =>
        SlowMo > 0 ? Task.Delay(TimeSpan.FromMilliseconds(SlowMo), cancellationToken) : Task.CompletedTask;

    /// <summary>Launched on a user data directory that is kept.</summary>
    internal bool IsPersistent => _process is not null && !_ownsUserDataDir;

    /// <summary>Reached with <see cref="BrowserType.ConnectOverCDPAsync"/>; it may run on another machine.</summary>
    internal bool IsConnectedOverCdp => _process is null;

    internal string UserAgent { get; private set; } = string.Empty;

    /// <summary>Raised once when the browser closes or the connection is lost.</summary>
    public event EventHandler<Browser>? Disconnected;

    internal CdpConnection Connection { get; }

    /// <summary>The browser product string, e.g. "Chrome/159.0.0.0".</summary>
    public string Version { get; private set; } = string.Empty;

    /// <summary>False once the browser has closed or the connection to it was lost.</summary>
    public bool IsConnected => Volatile.Read(ref _closed) == 0 && Connection.IsOpen;

    /// <summary>The open contexts.</summary>
    public IReadOnlyList<BrowserContext> Contexts
    {
        get
        {
            lock (_contexts)
            {
                return _contexts.ToArray();
            }
        }
    }

    // defaultContext: options for the browser's default context, to list it in Contexts; null to leave it alone.
    internal async Task InitializeAsync(CancellationToken cancellationToken, BrowserNewContextOptions? defaultContext = null)
    {
        var info = await Connection.SendAsync("Browser.getVersion", null, null, cancellationToken).ConfigureAwait(false);
        Version = info.GetProperty("product").GetString() ?? string.Empty;
        UserAgent = info.GetProperty("userAgent").GetString() ?? string.Empty;
        if (defaultContext is not null)
        {
            var contexts = await Connection.SendAsync("Target.getBrowserContexts", null, null, cancellationToken).ConfigureAwait(false);
            _defaultContextId = contexts.TryGetProperty("defaultBrowserContextId", out var id)
                ? id.GetString()
                : throw new WebwrightException("This browser version does not identify its default context.");
            var context = new BrowserContext(this, null, defaultContext);
            lock (_contexts)
            {
                _contexts.Add(context);
            }
        }

        await StartAutoAttachAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Creates a new, isolated context with its own cookies and storage.</summary>
    public async Task<BrowserContext> NewContextAsync(BrowserNewContextOptions? options = null, CancellationToken cancellationToken = default)
    {
        options = options?.Clone() ?? new BrowserNewContextOptions();
        var state = await ValidateAsync(options, cancellationToken).ConfigureAwait(false);
        var response = await Connection.SendAsync(
            "Target.createBrowserContext",
            new { disposeOnDetach = true, proxyServer = options.Proxy?.Server, proxyBypassList = options.Proxy?.Bypass },
            null,
            cancellationToken).ConfigureAwait(false);
        var contextId = response.GetProperty("browserContextId").GetString()
            ?? throw new WebwrightException("The browser did not return a context id.");

        var context = new BrowserContext(this, contextId, options);
        lock (_contexts)
        {
            _contexts.Add(context);
        }

        try
        {
            await SetUpContextAsync(context, options, state, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await context.CloseAsync().ConfigureAwait(false);
            throw;
        }

        return context;
    }

    /// <summary>Checks the options before anything is created and loads the storage state they name.</summary>
    internal static async Task<StorageState?> ValidateAsync(BrowserNewContextOptions options, CancellationToken cancellationToken)
    {
        if (options.ViewportSize is null && (options.IsMobile || options.DeviceScaleFactor is not null || options.ScreenSize is not null))
        {
            throw new ArgumentException("IsMobile, DeviceScaleFactor and ScreenSize need a ViewportSize.", nameof(options));
        }

        if (options.ClientCertificates is { Count: > 0 })
        {
            throw new NotSupportedException("ClientCertificates is not supported: this library cannot give Chrome a client certificate.");
        }

        if (options.RecordVideoFps is { } fps && (fps <= 0 || fps > 120))
        {
            throw new ArgumentOutOfRangeException(nameof(options), fps, "RecordVideoFps must be from 1 to 120.");
        }

        if (options.StorageState is not null && options.StorageStatePath is not null)
        {
            throw new ArgumentException("Set StorageState or StorageStatePath, not both.", nameof(options));
        }

        BrowserContext.Validate(options.Geolocation);
        return options.StorageStatePath is { } path
            ? await StorageState.LoadAsync(path, cancellationToken).ConfigureAwait(false)
            : options.StorageState;
    }

    internal static async Task SetUpContextAsync(
        BrowserContext context, BrowserNewContextOptions options, StorageState? state, CancellationToken cancellationToken)
    {
        await context.ConfigureDownloadsAsync(cancellationToken).ConfigureAwait(false);

        if (options.Permissions is { } permissions)
        {
            await context.GrantPermissionsAsync(permissions, null, cancellationToken).ConfigureAwait(false);
        }

        if (state is not null)
        {
            await context.RestoreStorageStateAsync(state, cancellationToken).ConfigureAwait(false);
        }

        if (options.RecordHarPath is { } har)
        {
            context.StartHar(har);
        }

        if (options.RecordHar is { } recorded)
        {
            context.StartHar(recorded.Path, new HarRecordOptions { UrlGlob = recorded.UrlFilter, OmitContent = recorded.Content == HarContentPolicy.Omit });
        }
    }

    /// <summary>
    /// Convenience: creates a fresh context and opens one page in it. The context belongs to the page: closing the
    /// page with <see cref="Page.CloseAsync"/> closes it too, unless other pages are open in it by then.
    /// </summary>
    public async Task<Page> NewPageAsync(BrowserNewContextOptions? options = null, CancellationToken cancellationToken = default)
    {
        var context = await NewContextAsync(options, cancellationToken).ConfigureAwait(false);
        try
        {
            var page = await context.NewPageAsync(cancellationToken).ConfigureAwait(false);
            page.OwnsContext = true;
            return page;
        }
        catch
        {
            await context.CloseAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal void RemoveContext(BrowserContext context)
    {
        lock (_contexts)
        {
            _contexts.Remove(context);
        }
    }

    /// <summary>
    /// Closes the browser and every page in it. For a browser reached with <see cref="BrowserType.ConnectOverCDPAsync"/>,
    /// only the contexts created here are closed; the browser keeps running and is just disconnected.
    /// </summary>
    public async Task CloseAsync()
    {
        // Not _closed: a browser that crashed or disconnected still has a process and a profile to clean up.
        if (Interlocked.Exchange(ref _closeStarted, 1) == 1)
        {
            return;
        }

        Volatile.Write(ref _closed, 1);

        // Recordings are written while response bodies can still be read.
        Exception? harFailure = null;
        foreach (var context in Contexts)
        {
            try
            {
                await context.StopHarAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                || (ex is WebwrightException && !Connection.IsOpen))
            {
                harFailure = ex;
            }
        }

        try
        {
            if (Connection.IsOpen && _process is null)
            {
                // The browser stays: give its own context its downloads back.
                foreach (var context in Contexts.Where(c => c.Id is null && c.HandlesDownloads))
                {
                    await Connection.SendAsync("Browser.setDownloadBehavior", new { behavior = "default" }, null).ConfigureAwait(false);
                }

                foreach (var context in Contexts.Where(c => c.Id is not null))
                {
                    await Connection.SendAsync("Target.disposeBrowserContext", new { browserContextId = context.Id }, null).ConfigureAwait(false);
                }
            }
            else if (Connection.IsOpen)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await Connection.SendAsync("Browser.close", null, null, timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is WebwrightException or OperationCanceledException)
        {
            // The browser may already be going away; the process is cleaned up below regardless.
        }

        await Connection.DisposeAsync().ConfigureAwait(false);
        if (_process is not null)
        {
            DisposeSignals();
            // A persistent profile is given longer to be written out, and is never deleted.
            await _process.ShutdownAsync(TimeSpan.FromSeconds(_ownsUserDataDir ? 5 : 20)).ConfigureAwait(false);
            _process.Dispose();
            if (_ownsUserDataDir)
            {
                ChromeProcess.DeleteProfile(_process.UserDataDir);
            }

            AppDomain.CurrentDomain.ProcessExit -= OnHostExit;
        }

        MarkContextsClosed();
        foreach (var context in Contexts)
        {
            await context.FinishVideosAsync().ConfigureAwait(false);
            await context.DisposeApiRequestAsync().ConfigureAwait(false);
        }
        RaiseDisconnected();
        if (harFailure is not null)
        {
            throw new WebwrightException($"The browser closed, but a HAR could not be written: {harFailure.Message}", harFailure);
        }
    }

    /// <summary>Like <see cref="CloseAsync"/>.</summary>
    public ValueTask DisposeAsync() => new(CloseAsync());

    private void OnConnectionClosed()
    {
        Volatile.Write(ref _closed, 1);
        MarkContextsClosed();

        // While closing, CloseAsync reports it once everything is cleaned up.
        if (Volatile.Read(ref _closeStarted) == 0)
        {
            RaiseDisconnected();
        }
    }

    private void RaiseDisconnected()
    {
        if (Interlocked.Exchange(ref _disconnectedRaised, 1) == 0)
        {
            Disconnected?.Invoke(this, this);
        }
    }

    // The host is exiting without having closed a browser with a temporary profile: leave neither behind.
    private void OnHostExit(object? sender, EventArgs e) => CleanUpOnHostExit();

    internal void CleanUpOnHostExit()
    {
        // Nothing is left for a later CloseAsync.
        if (Interlocked.Exchange(ref _closeStarted, 1) == 1)
        {
            return;
        }

        _process!.Dispose();
        ChromeProcess.DeleteProfile(_process.UserDataDir);

        // Removes the contexts' download directories as well.
        MarkContextsClosed();
    }

    private void MarkContextsClosed()
    {
        BrowserContext[] contexts;
        lock (_contexts)
        {
            contexts = _contexts.ToArray();
        }

        foreach (var context in contexts)
        {
            context.MarkClosed();
        }
    }
}
