namespace TNagy.Webwright;

/// <summary>A running browser, with its contexts and pages.</summary>
public interface IBrowser : IAsyncDisposable
{
    /// <summary>The browser's version string.</summary>
    string Version { get; }

    /// <summary>Whether the library is still connected to the browser.</summary>
    bool IsConnected { get; }

    /// <summary>The contexts that are open in this browser.</summary>
    IReadOnlyList<IBrowserContext> Contexts { get; }

    /// <summary>Creates a new isolated context (its own cookies, storage and settings).</summary>
    Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Creates a new context and opens one page in it.</summary>
    Task<IPage> NewPageAsync(BrowserNewContextOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Closes the browser and everything in it.</summary>
    Task CloseAsync();
}
