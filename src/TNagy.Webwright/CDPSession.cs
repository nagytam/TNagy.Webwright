using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>A protocol event received by a <see cref="CDPSession"/>, such as "Network.requestWillBeSent".</summary>
public sealed record CDPEvent(string Method, JsonElement Params);

/// <summary>
/// Raw access to the Chrome DevTools Protocol, for what the library has no API for. It is a session of its own:
/// the domains enabled here do not affect the library's, and end with <see cref="DetachAsync"/>. Obtained from
/// <see cref="BrowserContext.NewCDPSessionAsync"/> or <see cref="Browser.NewBrowserCDPSessionAsync"/>.
/// </summary>
public sealed class CDPSession : IAsyncDisposable
{
    private readonly CdpConnection _connection;
    // A browser session of our own. A page session is attached through it, so that the library's auto-attach
    // never sees it.
    private readonly CdpSession _browserSession;
    private readonly EventQueue _events = new();
    private CdpSession _session;
    private int _detached;

    private CDPSession(CdpConnection connection, CdpSession browserSession)
    {
        _connection = connection;
        _browserSession = browserSession;
        _session = browserSession;
    }

    /// <summary>
    /// Raised for every event of this session, in order and away from the protocol's receive loop. Events only
    /// arrive for domains that were enabled with <see cref="SendAsync"/>.
    /// </summary>
    public event Action<CDPEvent>? EventReceived;

    /// <summary>Raised once when the session ends: detached, or its page or browser closed.</summary>
    public event Action? Detached;

    public bool IsDetached => Volatile.Read(ref _detached) == 1;

    internal static async Task<CDPSession> CreateAsync(CdpConnection connection, string? targetId, CancellationToken cancellationToken)
    {
        var attached = await connection.SendAsync("Target.attachToBrowserTarget", null, null, cancellationToken).ConfigureAwait(false);
        var browserSession = new CdpSession(connection, attached.GetProperty("sessionId").GetString()!);
        var result = new CDPSession(connection, browserSession);
        try
        {
            if (targetId is not null)
            {
                var page = await browserSession.SendAsync(
                    "Target.attachToTarget", new { targetId, flatten = true }, cancellationToken).ConfigureAwait(false);
                result._session = new CdpSession(connection, page.GetProperty("sessionId").GetString()!);
                browserSession.EventReceived += result.OnParentEvent;
            }

            result._session.EventReceived += result.OnEvent;
            connection.Closed += result.MarkDetached;
            return result;
        }
        catch
        {
            await result.DetachAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Sends a protocol command and returns its result.</summary>
    /// <param name="method">"Domain.method".</param>
    /// <param name="parameters">An object that serializes to the command's parameters; property names become camelCase.</param>
    /// <param name="cancellationToken">Stops waiting for the answer.</param>
    public Task<JsonElement> SendAsync(string method, object? parameters = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        return IsDetached
            ? Task.FromException<JsonElement>(new TargetClosedException($"Cannot send \"{method}\": the session is detached."))
            : _session.SendAsync(method, parameters, cancellationToken);
    }

    /// <summary>Calls <paramref name="handler"/> for events named <paramref name="method"/> until the result is disposed.</summary>
    public IDisposable On(string method, Action<JsonElement> handler)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        ArgumentNullException.ThrowIfNull(handler);
        void Filter(CDPEvent e)
        {
            if (e.Method == method)
            {
                handler(e.Params);
            }
        }

        EventReceived += Filter;
        return new Subscription(() => EventReceived -= Filter);
    }

    /// <summary>Ends the session. Safe to call more than once.</summary>
    public async Task DetachAsync()
    {
        if (IsDetached)
        {
            return;
        }

        try
        {
            if (_connection.IsOpen)
            {
                // Takes the page session with it.
                await _connection.SendAsync("Target.detachFromTarget", new { sessionId = _browserSession.SessionId }, null).ConfigureAwait(false);
            }
        }
        catch (WebwrightException)
        {
            // Already gone.
        }

        MarkDetached();
    }

    public ValueTask DisposeAsync() => new(DetachAsync());

    private void OnEvent(string method, JsonElement parameters)
    {
        var e = new CDPEvent(method, parameters);
        _events.Post(() => EventReceived?.Invoke(e));
    }

    private void OnParentEvent(string method, JsonElement parameters)
    {
        if (method == "Target.detachedFromTarget" && parameters.GetProperty("sessionId").GetString() == _session.SessionId)
        {
            // The page is gone; the browser session has no further use.
            _ = DetachAsync();
        }
    }

    private void MarkDetached()
    {
        if (Interlocked.Exchange(ref _detached, 1) == 1)
        {
            return;
        }

        _connection.Closed -= MarkDetached;
        _session.Abort(method => new TargetClosedException($"Cannot complete \"{method}\": the session is detached."));
        _session.Dispose();
        _browserSession.Dispose();
        _events.Post(() => Detached?.Invoke());
    }

    private sealed class Subscription(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}

public sealed partial class BrowserContext
{
    /// <summary>Opens a raw protocol session to a page of this context.</summary>
    public Task<CDPSession> NewCDPSessionAsync(Page page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.Context != this)
        {
            throw new ArgumentException("The page belongs to another context.", nameof(page));
        }

        return CDPSession.CreateAsync(Browser.Connection, page.TargetId, cancellationToken);
    }
}

public sealed partial class Browser
{
    /// <summary>Opens a raw protocol session to the browser itself.</summary>
    public Task<CDPSession> NewBrowserCDPSessionAsync(CancellationToken cancellationToken = default) =>
        CDPSession.CreateAsync(Connection, null, cancellationToken);
}
