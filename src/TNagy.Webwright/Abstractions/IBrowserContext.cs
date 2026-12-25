namespace TNagy.Webwright;

/// <summary>An isolated browser context: its own cookies, storage and pages.</summary>
public interface IBrowserContext : IAsyncDisposable
{
    /// <summary>The browser this context belongs to.</summary>
    IBrowser Browser { get; }

    /// <summary>The default timeout for actions, in milliseconds.</summary>
    double DefaultTimeout { get; }

    /// <summary>The pages open in this context.</summary>
    IReadOnlyList<IPage> Pages { get; }

    /// <summary>Sets <see cref="DefaultTimeout"/>, in milliseconds.</summary>
    void SetDefaultTimeout(double milliseconds);

    /// <summary>Opens a new page in this context.</summary>
    Task<IPage> NewPageAsync(CancellationToken cancellationToken = default);

    /// <summary>Adds cookies to the context.</summary>
    Task AddCookiesAsync(IEnumerable<Cookie> cookies, CancellationToken cancellationToken = default);

    /// <summary>The cookies the context holds.</summary>
    Task<IReadOnlyList<Cookie>> CookiesAsync(CancellationToken cancellationToken = default);

    /// <summary>Removes all cookies from the context.</summary>
    Task ClearCookiesAsync(CancellationToken cancellationToken = default);

    /// <summary>Grants the browser permissions, optionally only for one origin.</summary>
    Task GrantPermissionsAsync(IEnumerable<string> permissions, string? origin = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the next page to open in this context.</summary>
    Task<IPage> WaitForPageAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="action"/> and waits for the page it opens.</summary>
    Task<IPage> RunAndWaitForPageAsync(Func<Task> action, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Closes the context and its pages.</summary>
    Task CloseAsync();

    /// <summary>Routes requests from any page of the context whose URL matches the glob.</summary>
    Task RouteAsync(string urlGlob, Func<Route, Task> handler, RouteOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Routes requests from any page of the context whose URL matches the pattern.</summary>
    Task RouteAsync(System.Text.RegularExpressions.Regex url, Func<Route, Task> handler, RouteOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Mocks WebSockets any page of the context opens whose URL matches the glob, including pages opened later.</summary>
    Task RouteWebSocketAsync(string urlGlob, Action<WebSocketRoute> handler, CancellationToken cancellationToken = default);

    /// <summary>Mocks WebSockets any page of the context opens whose URL matches the pattern, including pages opened later.</summary>
    Task RouteWebSocketAsync(System.Text.RegularExpressions.Regex url, Action<WebSocketRoute> handler, CancellationToken cancellationToken = default);
}
