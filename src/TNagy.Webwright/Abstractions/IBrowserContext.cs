using System.Text.RegularExpressions;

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

    /// <summary>
    /// Runs <paramref name="script"/> in every document and frame of every page of the context, popups included,
    /// loaded from now on, before the page's own scripts.
    /// </summary>
    Task AddInitScriptAsync(string script, CancellationToken cancellationToken = default);

    /// <summary>Makes HTTP requests from .NET that share this context's cookies.</summary>
    ApiRequestContext ApiRequest { get; }

    /// <summary>Takes back every permission granted to the context.</summary>
    Task ClearPermissionsAsync(CancellationToken cancellationToken = default);

    /// <summary>Controls the time the context's pages see.</summary>
    Clock Clock { get; }

    /// <summary>Raised when a page of the context starts a download.</summary>
    event EventHandler<Download>? Download;

    /// <inheritdoc cref="TNagy.Webwright.Page.ExposeBindingAsync"/>
    Task ExposeBindingAsync(string name, Delegate callback, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="TNagy.Webwright.Page.ExposeFunctionAsync"/>
    Task ExposeFunctionAsync(string name, Delegate callback, CancellationToken cancellationToken = default);

    /// <summary>Opens a raw protocol session to a page of this context.</summary>
    Task<CDPSession> NewCDPSessionAsync(IPage page, CancellationToken cancellationToken = default);

    /// <summary>Raised for every new page of the context, popups included.</summary>
    event EventHandler<IPage>? Page;

    /// <summary>Raised once when the context closes.</summary>
    event EventHandler<IBrowserContext>? Close;

    /// <summary>Raised for each console message of any page of the context.</summary>
    event EventHandler<ConsoleMessage>? Console;

    /// <summary>Raised when any page or service worker of the context makes a request.</summary>
    event EventHandler<Request>? Request;

    /// <summary>Raised when a request fails: network errors, blocked or aborted requests.</summary>
    event EventHandler<Request>? RequestFailed;

    /// <summary>Raised when a request has received its whole response. An HTTP error status is not a failure.</summary>
    event EventHandler<Request>? RequestFinished;

    /// <summary>Raised when the headers of a response arrive.</summary>
    event EventHandler<Response>? Response;

    Task RouteAsync(Func<string, bool> url, Func<Route, Task> handler, RouteOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Answers requests of the context from a recorded HTTP Archive.</summary>
    Task RouteFromHarAsync(string path, RouteFromHarOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Replaces the headers sent with every request of the context.</summary>
    Task SetExtraHttpHeadersAsync(IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the position <c>navigator.geolocation</c> reports in every page, or with null removes it. Pages also need
    /// the "geolocation" permission.
    /// </summary>
    Task SetGeolocationAsync(Geolocation? geolocation, CancellationToken cancellationToken = default);

    /// <summary>Emulates a lost, or restored, network connection for every page and service worker of the context.</summary>
    Task SetOfflineAsync(bool offline, CancellationToken cancellationToken = default);

    /// <summary>
    /// The cookies of the context and the <c>localStorage</c>, optionally also IndexedDB, of the origins it has
    /// visited. <c>sessionStorage</c> is not included. Storage of origins visited before the library was attached to
    /// a persistent or running browser is not found until they are visited again.
    /// </summary>
    Task<string> StorageStateAsync(BrowserContextStorageStateOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Replaces the cookies and storage of the context with the ones in a file written by <see cref="StorageStateAsync"/>.</summary>
    Task SetStorageStateAsync(string storageStatePath, CancellationToken cancellationToken = default);

    /// <summary>Records traces of the context's pages with a self-contained viewer.</summary>
    ContextTracing Tracing { get; }

    Task UnrouteAllAsync();

    /// <summary>Removes the routes registered with this pattern, or only the one with this handler.</summary>
    Task UnrouteAsync(string urlGlob, Func<Route, Task>? handler = null);

    Task UnrouteAsync(Regex url, Func<Route, Task>? handler = null);

    Task UnrouteAsync(Func<string, bool> url, Func<Route, Task>? handler = null);

    /// <summary>Background pages of extensions. Always empty: Chromium no longer has them.</summary>
    IReadOnlyList<IPage> BackgroundPages { get; }
}
