namespace TNagy.Webwright;

/// <summary>Launches and connects to a kind of browser.</summary>
public interface IBrowserType
{
    /// <summary>The browser's name, such as <c>chromium</c>.</summary>
    string Name { get; }

    /// <summary>Launches a browser.</summary>
    Task<IBrowser> LaunchAsync(BrowserTypeLaunchOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Launches a browser with a persistent profile in <paramref name="userDataDir"/> and returns its only context.</summary>
    Task<IBrowserContext> LaunchPersistentContextAsync(
        string userDataDir, BrowserTypeLaunchPersistentContextOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Connects to a running browser through its Chrome DevTools Protocol endpoint.</summary>
    Task<IBrowser> ConnectOverCDPAsync(string endpointUrl, ConnectOverCDPOptions? options = null, CancellationToken cancellationToken = default);
}
