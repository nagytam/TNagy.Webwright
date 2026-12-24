using Sharpwright.Internal;
using Sharpwright.Internal.Cdp;

namespace Sharpwright;

/// <summary>A running browser instance. Create isolated <see cref="BrowserContext"/>s from it.</summary>
public sealed class Browser : IAsyncDisposable
{
    private readonly List<BrowserContext> _contexts = new();
    private readonly ChromeProcess _process;
    private int _closed;

    internal Browser(CdpConnection connection, ChromeProcess process)
    {
        Connection = connection;
        _process = process;
        connection.Closed += OnConnectionClosed;
    }

    /// <summary>Raised once when the browser closes or the connection is lost.</summary>
    public event Action? Disconnected;

    internal CdpConnection Connection { get; }

    /// <summary>The browser product string, e.g. "Chrome/159.0.0.0".</summary>
    public string Version { get; private set; } = string.Empty;

    public bool IsConnected => Volatile.Read(ref _closed) == 0 && Connection.IsOpen;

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

    internal async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var info = await Connection.SendAsync("Browser.getVersion", null, null, cancellationToken).ConfigureAwait(false);
        Version = info.GetProperty("product").GetString() ?? string.Empty;
    }

    /// <summary>Creates a new, isolated context with its own cookies and storage.</summary>
    public async Task<BrowserContext> NewContextAsync(BrowserNewContextOptions? options = null, CancellationToken cancellationToken = default)
    {
        var response = await Connection.SendAsync(
            "Target.createBrowserContext", new { disposeOnDetach = true }, null, cancellationToken).ConfigureAwait(false);
        var contextId = response.GetProperty("browserContextId").GetString()
            ?? throw new SharpwrightException("The browser did not return a context id.");

        var context = new BrowserContext(this, contextId, options ?? new BrowserNewContextOptions());
        lock (_contexts)
        {
            _contexts.Add(context);
        }

        return context;
    }

    /// <summary>Convenience: creates a fresh context and opens one page in it.</summary>
    public async Task<Page> NewPageAsync(BrowserNewContextOptions? options = null, CancellationToken cancellationToken = default)
    {
        var context = await NewContextAsync(options, cancellationToken).ConfigureAwait(false);
        return await context.NewPageAsync(cancellationToken).ConfigureAwait(false);
    }

    internal void RemoveContext(BrowserContext context)
    {
        lock (_contexts)
        {
            _contexts.Remove(context);
        }
    }

    /// <summary>Closes the browser and every page in it.</summary>
    public async Task CloseAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1)
        {
            return;
        }

        try
        {
            if (Connection.IsOpen)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await Connection.SendAsync("Browser.close", null, null, timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is SharpwrightException or OperationCanceledException)
        {
            // The browser may already be going away; the process is cleaned up below regardless.
        }

        await Connection.DisposeAsync().ConfigureAwait(false);
        await _process.ShutdownAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        _process.Dispose();
        DeleteUserDataDirectory(_process.UserDataDir);
        MarkContextsClosed();
        Disconnected?.Invoke();
    }

    public ValueTask DisposeAsync() => new(CloseAsync());

    private void OnConnectionClosed()
    {
        Volatile.Write(ref _closed, 1);
        MarkContextsClosed();
        Disconnected?.Invoke();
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

    private static void DeleteUserDataDirectory(string directory)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }

                return;
            }
            catch (IOException)
            {
                Thread.Sleep(200);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
    }
}
