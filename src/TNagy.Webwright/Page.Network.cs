using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Network events and routing of one page, its frames and workers included.</summary>
public sealed partial class Page
{
    /// <summary>Raised when the page makes a request.</summary>
    public event EventHandler<Request>? Request;

    /// <summary>Raised when the headers of a response arrive.</summary>
    public event EventHandler<Response>? Response;

    /// <summary>Raised when a request has received its whole response. An HTTP error status is not a failure.</summary>
    public event EventHandler<Request>? RequestFinished;

    /// <summary>Raised when a request fails: network errors, blocked or aborted requests.</summary>
    public event EventHandler<Request>? RequestFailed;

    /// <summary>Raised when the page or one of its workers opens a WebSocket.</summary>
    public event EventHandler<WebSocket>? WebSocket;

    /// <summary>Makes HTTP requests from .NET that share the cookies of this page's context.</summary>
    public ApiRequestContext ApiRequest => Context.ApiRequest;

    internal NetworkManager Network { get; private set; } = null!;

    internal RouteTable Routes { get; } = new();

    internal bool HasRoutes => !Routes.IsEmpty;

    // ----- Waiting -----

    /// <summary>Waits for the next request whose URL matches the glob. Call it before the action that makes it.</summary>
    public Task<Request> WaitForRequestAsync(string urlGlob, double? timeout = null, CancellationToken cancellationToken = default) =>
        RequestWaiter(ByUrl(UrlMatcher.From(Context.ResolveGlob(urlGlob))), null, timeout, cancellationToken);

    /// <summary>Waits for the next matching request. Start it before what causes the request.</summary>
    public Task<Request> WaitForRequestAsync(Regex url, double? timeout = null, CancellationToken cancellationToken = default) =>
        RequestWaiter(ByUrl(UrlMatcher.From(url)), null, timeout, cancellationToken);

    /// <summary>Waits for the next matching request. Start it before what causes the request.</summary>
    public Task<Request> WaitForRequestAsync(Func<Request, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default) =>
        RequestWaiter(predicate, null, timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and returns the matching request it causes.</summary>
    public Task<Request> RunAndWaitForRequestAsync(Func<Task> action, string urlGlob, double? timeout = null, CancellationToken cancellationToken = default) =>
        RequestWaiter(ByUrl(UrlMatcher.From(Context.ResolveGlob(urlGlob))), action, timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and returns the matching request it causes.</summary>
    public Task<Request> RunAndWaitForRequestAsync(Func<Task> action, Func<Request, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default) =>
        RequestWaiter(predicate, action, timeout, cancellationToken);

    /// <summary>Waits for the next response whose URL matches the glob.</summary>
    public Task<Response> WaitForResponseAsync(string urlGlob, double? timeout = null, CancellationToken cancellationToken = default) =>
        ResponseWaiter(ResponseByUrl(UrlMatcher.From(Context.ResolveGlob(urlGlob))), null, timeout, cancellationToken);

    /// <summary>Waits for the next matching response. Start it before what causes the request.</summary>
    public Task<Response> WaitForResponseAsync(Regex url, double? timeout = null, CancellationToken cancellationToken = default) =>
        ResponseWaiter(ResponseByUrl(UrlMatcher.From(url)), null, timeout, cancellationToken);

    /// <summary>Waits for the next matching response. Start it before what causes the request.</summary>
    public Task<Response> WaitForResponseAsync(Func<Response, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default) =>
        ResponseWaiter(predicate, null, timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and returns the matching response it causes.</summary>
    public Task<Response> RunAndWaitForResponseAsync(Func<Task> action, string urlGlob, double? timeout = null, CancellationToken cancellationToken = default) =>
        ResponseWaiter(ResponseByUrl(UrlMatcher.From(Context.ResolveGlob(urlGlob))), action, timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and returns the matching response it causes.</summary>
    public Task<Response> RunAndWaitForResponseAsync(Func<Task> action, Func<Response, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default) =>
        ResponseWaiter(predicate, action, timeout, cancellationToken);

    /// <summary>Waits for the page to open a WebSocket.</summary>
    public Task<WebSocket> WaitForWebSocketAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        EventWaiter.WaitEventAsync<WebSocket>(
            h => WebSocket += h, h => WebSocket -= h, null, timeout ?? DefaultTimeout, "waiting for a WebSocket", cancellationToken);

    /// <summary>Runs <paramref name="action"/> and returns the WebSocket it opens.</summary>
    public Task<WebSocket> RunAndWaitForWebSocketAsync(Func<Task> action, double? timeout = null, CancellationToken cancellationToken = default) =>
        EventWaiter.WaitEventAsync<WebSocket>(
            h => WebSocket += h, h => WebSocket -= h, action, timeout ?? DefaultTimeout, "waiting for a WebSocket", cancellationToken);

    private static Func<Request, bool> ByUrl(UrlMatcher matcher) => r => matcher.Matches(r.Url);

    private static Func<Response, bool> ResponseByUrl(UrlMatcher matcher) => r => matcher.Matches(r.Url);

    private Task<Request> RequestWaiter(Func<Request, bool> predicate, Func<Task>? action, double? timeout, CancellationToken cancellationToken)
    {
        var (subscribe, unsubscribe) = EventWaiter.Adapt<Request>(h => Request += h, h => Request -= h);
        return BrowserContext.Matching(subscribe, unsubscribe, predicate, action, timeout ?? DefaultTimeout, "waiting for a request", cancellationToken);
    }

    private Task<Response> ResponseWaiter(Func<Response, bool> predicate, Func<Task>? action, double? timeout, CancellationToken cancellationToken)
    {
        var (subscribe, unsubscribe) = EventWaiter.Adapt<Response>(h => Response += h, h => Response -= h);
        return BrowserContext.Matching(subscribe, unsubscribe, predicate, action, timeout ?? DefaultTimeout, "waiting for a response", cancellationToken);
    }

    // ----- Routing -----

    /// <summary>
    /// Intercepts requests of this page, its frames and workers. See
    /// <see cref="BrowserContext.RouteAsync(string, Func{Route, Task}, RouteOptions?, CancellationToken)"/>; the
    /// context's version also covers popups from their first request and service workers.
    /// </summary>
    public Task RouteAsync(string urlGlob, Func<Route, Task> handler, RouteOptions? options = null, CancellationToken cancellationToken = default) =>
        AddRouteAsync(UrlMatcher.From(Context.ResolveGlob(urlGlob)), handler, options, cancellationToken);

    /// <inheritdoc cref="RouteAsync(string, Func{Route, Task}, RouteOptions?, CancellationToken)"/>
    public Task RouteAsync(Regex url, Func<Route, Task> handler, RouteOptions? options = null, CancellationToken cancellationToken = default) =>
        AddRouteAsync(UrlMatcher.From(url), handler, options, cancellationToken);

    /// <inheritdoc cref="RouteAsync(string, Func{Route, Task}, RouteOptions?, CancellationToken)"/>
    public Task RouteAsync(Func<string, bool> url, Func<Route, Task> handler, RouteOptions? options = null, CancellationToken cancellationToken = default) =>
        AddRouteAsync(UrlMatcher.From(url), handler, options, cancellationToken);

    /// <summary>Removes the page's routes registered with this pattern, or only the one with this handler.</summary>
    public Task UnrouteAsync(string urlGlob, Func<Route, Task>? handler = null) => RemoveRoutesAsync(Context.ResolveGlob(urlGlob), handler);

    /// <summary>Removes the page's routes registered with this pattern, or only the one with this handler.</summary>
    public Task UnrouteAsync(Regex url, Func<Route, Task>? handler = null) => RemoveRoutesAsync(url, handler);

    /// <summary>Removes the page's routes registered with this pattern, or only the one with this handler.</summary>
    public Task UnrouteAsync(Func<string, bool> url, Func<Route, Task>? handler = null) => RemoveRoutesAsync(url, handler);

    /// <summary>Removes every route of the page.</summary>
    public Task UnrouteAllAsync() => RemoveRoutesAsync(null, null);

    /// <summary>Playwright's name for <see cref="RouteFromHarAsync"/>.</summary>
    public Task RouteFromHARAsync(string path, RouteFromHarOptions? options = null, CancellationToken cancellationToken = default) =>
        RouteFromHarAsync(path, options, cancellationToken);

    /// <summary>Answers requests of this page from a recorded HTTP Archive.</summary>
    public async Task RouteFromHarAsync(string path, RouteFromHarOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (options?.Update == true)
        {
            throw new NotSupportedException("Updating a HAR file while routing is not supported. Record one with StartHarAsync.");
        }

        var replay = await HarReplay.LoadAsync(path, options ?? new RouteFromHarOptions(), cancellationToken).ConfigureAwait(false);
        await AddRouteAsync(replay.Matcher, replay.HandleAsync, null, cancellationToken).ConfigureAwait(false);
    }

    private Task AddRouteAsync(UrlMatcher matcher, Func<Route, Task> handler, RouteOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (IsClosed)
        {
            throw new TargetClosedException("Cannot add a route: the page is closed.");
        }

        Routes.Add(matcher, handler, options?.Times);
        return Network.UpdateInterceptionAsync().WaitAsync(cancellationToken);
    }

    private Task RemoveRoutesAsync(object? pattern, Func<Route, Task>? handler)
    {
        Routes.Remove(pattern, handler);
        return Network.UpdateInterceptionAsync();
    }

    // ----- Events -----

    internal void RaiseRequest(Request request)
    {
        RecordRequest(request);
        EventWaiter.RaiseEvent(Request, this, request);
    }

    internal void RaiseResponse(Response response) => EventWaiter.RaiseEvent(Response, this, response);

    internal void RaiseRequestFinished(Request request) => EventWaiter.RaiseEvent(RequestFinished, this, request);

    internal void RaiseRequestFailed(Request request) => EventWaiter.RaiseEvent(RequestFailed, this, request);

    internal void RaiseWebSocket(WebSocket socket) => EventWaiter.RaiseEvent(WebSocket, this, socket);

    /// <summary>The response of the navigation with this loader id, once the events up to now have been raised.</summary>
    internal async Task<Response?> NavigationResponseAsync(string? loaderId, bool expected, CancellationToken cancellationToken)
    {
        if (loaderId is null)
        {
            return null;
        }

        var request = Network.Navigation(loaderId);
        for (var attempt = 0; request is null && expected && attempt < 100; attempt++)
        {
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
            request = Network.Navigation(loaderId);
        }

        Response? response = null;
        if (request is not null)
        {
            response = await request.ResponseSource.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

            // A redirect hop's response completes first; the navigation's is the last one.
            while (request.RedirectedTo is { } next)
            {
                request = next;
                response = await request.ResponseSource.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            await Context.Events.DrainAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return response;
    }
}
