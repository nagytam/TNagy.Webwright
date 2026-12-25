using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>Pages, popups and service workers, as the browser reports them.</summary>
public sealed partial class BrowserContext
{
    // Both guarded by _pages. _attached holds every page with a session, including those still being set up.
    private readonly Dictionary<string, Page> _attached = new();
    private readonly Dictionary<string, TaskCompletionSource<Page>> _ready = new();
    private readonly Dictionary<string, Worker> _serviceWorkers = new();
    private readonly Dictionary<string, NetworkManager> _serviceWorkerNetworks = new();

    /// <summary>Raised for every new page of the context, popups included.</summary>
    public event EventHandler<Page>? Page;

    /// <summary>Raised when a service worker of the context starts. Handlers run before the worker's script.</summary>
    public event EventHandler<Worker>? ServiceWorker;

    /// <summary>
    /// Background pages of extensions. Chromium removed them with Manifest V2, so this is always empty.
    /// </summary>
    public IReadOnlyList<IPage> BackgroundPages => Array.Empty<IPage>();

    /// <summary>Deprecated: Chromium does not emit background pages, so this event is never raised.</summary>
    public event EventHandler<Page>? BackgroundPage
    {
        add { }
        remove { }
    }

    /// <summary>The service workers that are running.</summary>
    public IReadOnlyList<Worker> ServiceWorkers
    {
        get
        {
            lock (_pages)
            {
                return _serviceWorkers.Values.ToArray();
            }
        }
    }

    /// <summary>Waits for the next new page. Call it before the action that opens the page.</summary>
    public Task<Page> WaitForPageAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        PageWaiter(null, timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and returns the page it opens.</summary>
    public Task<Page> RunAndWaitForPageAsync(Func<Task> action, double? timeout = null, CancellationToken cancellationToken = default) =>
        PageWaiter(action, timeout, cancellationToken);

    /// <summary>Returns a running service worker, waiting for one to start if there is none.</summary>
    public async Task<Worker> WaitForServiceWorkerAsync(double? timeout = null, CancellationToken cancellationToken = default)
    {
        var (subscribe, unsubscribe) = EventWaiter.Adapt<Worker>(h => ServiceWorker += h, h => ServiceWorker -= h);
        return await EventWaiter.WaitAsync<Worker>(
            handler =>
            {
                subscribe(handler);

                // One that is already running needs no event.
                if (ServiceWorkers is [var running, ..])
                {
                    handler(running);
                }
            },
            unsubscribe,
            null,
            timeout ?? DefaultTimeout,
            "waiting for a service worker",
            cancellationToken).ConfigureAwait(false);
    }

    private Task<Page> PageWaiter(Func<Task>? action, double? timeout, CancellationToken cancellationToken) =>
        EventWaiter.WaitEventAsync<Page>(
            h => Page += h, h => Page -= h, action, timeout ?? DefaultTimeout, "waiting for a page", cancellationToken);

    private TaskCompletionSource<Page> PageFor(string targetId)
    {
        lock (_pages)
        {
            if (!_ready.TryGetValue(targetId, out var ready))
            {
                _ready[targetId] = ready = new TaskCompletionSource<Page>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            return ready;
        }
    }

    private async Task CloseTargetAsync(string targetId)
    {
        try
        {
            await Browser.Connection.SendAsync("Target.closeTarget", new { targetId }, null).ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The target is already gone.
        }
    }

    // paused: false for a page that was running before the library attached to it.
    internal void OnPageAttached(CdpSession session, string targetId, string? openerId, bool paused)
    {
        var page = new Page(this, session, targetId);
        Page? opener;
        lock (_pages)
        {
            _attached[session.SessionId!] = page;
            opener = openerId is null ? null : _attached.Values.FirstOrDefault(p => p.TargetId == openerId);
        }

        page.Close += (_, _) =>
        {
            RaisePageClose(page);
            lock (_pages)
            {
                _pages.Remove(page);
                _attached.Remove(session.SessionId!);

                // A failed setup stays until NewPageAsync has seen it.
                if (_ready.TryGetValue(targetId, out var closed) && closed.Task.IsCompletedSuccessfully)
                {
                    _ready.Remove(targetId);
                }
            }
        };

        var ready = PageFor(targetId);
        _ = Task.Run(async () =>
        {
            try
            {
                await page.InitializeAsync(_options, opener, paused, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                ready.TrySetException(ex);
                _ = ready.Task.Exception;
                // A new tab of a browser we connected to may be one its user opened: leave that open. Those asked
                // for with NewPageAsync are closed there.
                if (paused && !(Id is null && Browser.IsConnectedOverCdp))
                {
                    await page.CloseAsync().ConfigureAwait(false);
                }
                else
                {
                    // Someone else's tab: let it run and stop watching it.
                    if (paused)
                    {
                        await Browser.ReleaseAsync(session).ConfigureAwait(false);
                    }

                    page.MarkClosed();
                }

                return;
            }

            lock (_pages)
            {
                if (!page.IsClosed)
                {
                    _pages.Add(page);
                }
            }

            if (Tracing.Session is { } trace)
            {
                await Tracing.AttachAsync(page, trace).ConfigureAwait(false);
            }

            if (opener is not null)
            {
                Recorder?.OnPopup(page);
            }

            await ApplyContextSocketRoutesAsync(page).ConfigureAwait(false);
            ready.TrySetResult(page);
            opener?.RaisePopup(page);
            EventWaiter.RaiseEvent(Page, this, page);
        });
    }

    internal void OnServiceWorkerAttached(CdpSession session, string url)
    {
        var worker = new Worker(session, url, () => DefaultTimeout);
        var network = new NetworkManager(this, null, worker);
        lock (_pages)
        {
            _serviceWorkers[session.SessionId!] = worker;
            _serviceWorkerNetworks[session.SessionId!] = network;
        }

        // Sent before the resume below, so the script's first requests are seen.
        var observing = network.AttachAsync(session, interceptable: true);
        var emulation = ApplyServiceWorkerEmulation(session);

        _ = Task.Run(async () =>
        {
            try
            {
                var enable = session.SendAsync("Runtime.enable");
                EventWaiter.RaiseEvent(ServiceWorker, this, worker);
                var resume = session.SendAsync("Runtime.runIfWaitingForDebugger");
                await Task.WhenAll([enable, observing, resume, .. emulation]).ConfigureAwait(false);
            }
            catch (WebwrightException)
            {
                // The worker stopped while it was being set up.
            }
        });
    }

    internal void OnTargetDetached(string sessionId)
    {
        Page? page;
        Worker? worker;
        NetworkManager? network;
        lock (_pages)
        {
            _attached.TryGetValue(sessionId, out page);
            _serviceWorkers.Remove(sessionId, out worker);
            _serviceWorkerNetworks.Remove(sessionId, out network);
        }

        network?.Close();

        page?.MarkClosed();
        worker?.MarkClosed();
    }

    /// <summary>Waits until the pages that were open when the library attached have been set up.</summary>
    internal async Task WaitForExistingPagesAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        Task[] pending;
        lock (_pages)
        {
            pending = _ready.Values.Select(r => (Task)r.Task).ToArray();
        }

        // A tab that is hung or cannot be attached to is left out.
        await Task.WhenAny(Task.WhenAll(pending), Task.Delay(timeout, cancellationToken)).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
    }

    private void CloseTargets()
    {
        Page[] pages;
        Worker[] workers;
        lock (_pages)
        {
            pages = _attached.Values.ToArray();
            workers = _serviceWorkers.Values.ToArray();
            _serviceWorkers.Clear();
            foreach (var network in _serviceWorkerNetworks.Values)
            {
                network.Close();
            }

            _serviceWorkerNetworks.Clear();
            foreach (var ready in _ready.Values)
            {
                if (ready.TrySetException(new TargetClosedException("Cannot create a page: the context is closed.")))
                {
                    _ = ready.Task.Exception;
                }
            }
        }

        foreach (var page in pages)
        {
            page.MarkClosed();
        }

        foreach (var worker in workers)
        {
            worker.MarkClosed();
        }
    }
}
