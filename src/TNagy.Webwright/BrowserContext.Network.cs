using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Network events, routing and HAR files of the context.</summary>
public sealed partial class BrowserContext
{
    private readonly RouteTable _routes = new();
    private readonly object _harSync = new();
    private HarRecorder? _har;
    private ApiRequestContext? _apiRequest;

    /// <summary>Raised when any page or service worker of the context makes a request.</summary>
    public event EventHandler<Request>? Request;

    /// <summary>Raised when the headers of a response arrive.</summary>
    public event EventHandler<Response>? Response;

    /// <summary>Raised when a request has received its whole response. An HTTP error status is not a failure.</summary>
    public event EventHandler<Request>? RequestFinished;

    /// <summary>Raised when a request fails: network errors, blocked or aborted requests.</summary>
    public event EventHandler<Request>? RequestFailed;

    /// <summary>Raised when a page or worker of the context opens a WebSocket.</summary>
    public event Action<WebSocket>? WebSocket;

    /// <summary>
    /// Raised when a route handler of the context or of one of its pages throws. A request the handler had not
    /// resolved is aborted, which the page sees as a network error; this is where the reason shows up.
    /// </summary>
    public event Action<RouteFailure>? RouteHandlerFailed;

    /// <summary>Makes HTTP requests from .NET that share this context's cookies.</summary>
    public ApiRequestContext ApiRequest => LazyInitializer.EnsureInitialized(ref _apiRequest, CreateApiRequest);

    private ApiRequestContext CreateApiRequest() => new(
        new ApiRequestNewContextOptions
        {
            BaseUrl = _options.BaseUrl,
            UserAgent = _options.UserAgent,
            ExtraHttpHeaders = ApiHeaders(),
            IgnoreHttpsErrors = _options.IgnoreHttpsErrors,
            HttpCredentials = _options.HttpCredentials,
            Proxy = Proxy,
        },
        new BrowserCookieStore(this),
        () => DefaultTimeout)
    {
        BrowserContext = this,
    };

    private Dictionary<string, string> ApiHeaders()
    {
        var headers = ExtraHttpHeaders();
        if (_options.Locale is { } locale)
        {
            headers.TryAdd("accept-language", locale);
        }

        return headers;
    }

    /// <summary>Events of all pages of the context are raised here, one at a time and in order.</summary>
    internal EventQueue Events { get; } = new();

    internal bool HasRoutes => !_routes.IsEmpty;

    // ----- Waiting -----

    public Task<Request> WaitForRequestAsync(string urlGlob, double? timeout = null, CancellationToken cancellationToken = default) =>
        RequestWaiter(Url<Request>(UrlMatcher.From(ResolveGlob(urlGlob)), r => r.Url), null, timeout, cancellationToken);

    public Task<Request> WaitForRequestAsync(Regex url, double? timeout = null, CancellationToken cancellationToken = default) =>
        RequestWaiter(Url<Request>(UrlMatcher.From(url), r => r.Url), null, timeout, cancellationToken);

    public Task<Request> WaitForRequestAsync(Func<Request, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default) =>
        RequestWaiter(predicate, null, timeout, cancellationToken);

    public Task<Response> WaitForResponseAsync(string urlGlob, double? timeout = null, CancellationToken cancellationToken = default) =>
        ResponseWaiter(Url<Response>(UrlMatcher.From(ResolveGlob(urlGlob)), r => r.Url), null, timeout, cancellationToken);

    public Task<Response> WaitForResponseAsync(Regex url, double? timeout = null, CancellationToken cancellationToken = default) =>
        ResponseWaiter(Url<Response>(UrlMatcher.From(url), r => r.Url), null, timeout, cancellationToken);

    public Task<Response> WaitForResponseAsync(Func<Response, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default) =>
        ResponseWaiter(predicate, null, timeout, cancellationToken);

    private static Func<T, bool> Url<T>(UrlMatcher matcher, Func<T, string> url) => value => matcher.Matches(url(value));

    private Task<Request> RequestWaiter(Func<Request, bool> predicate, Func<Task>? action, double? timeout, CancellationToken cancellationToken) =>
        MatchingEvent(h => Request += h, h => Request -= h, predicate, action, timeout ?? DefaultTimeout, "waiting for a request", cancellationToken);

    private Task<Response> ResponseWaiter(Func<Response, bool> predicate, Func<Task>? action, double? timeout, CancellationToken cancellationToken) =>
        MatchingEvent(h => Response += h, h => Response -= h, predicate, action, timeout ?? DefaultTimeout, "waiting for a response", cancellationToken);

    /// <summary>An <see cref="Matching{T}"/> for a (sender, argument) event.</summary>
    private Task<T> MatchingEvent<T>(
        Action<EventHandler<T>> add,
        Action<EventHandler<T>> remove,
        Func<T, bool> predicate,
        Func<Task>? action,
        double timeout,
        string description,
        CancellationToken cancellationToken)
    {
        var (subscribe, unsubscribe) = EventWaiter.Adapt(add, remove);
        return Matching(subscribe, unsubscribe, predicate, action, timeout, description, cancellationToken);
    }

    /// <summary>An <see cref="EventWaiter"/> for the first value the predicate accepts.</summary>
    internal static Task<T> Matching<T>(
        Action<Action<T>> subscribe,
        Action<Action<T>> unsubscribe,
        Func<T, bool> predicate,
        Func<Task>? action,
        double timeout,
        string description,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var handlers = new Dictionary<Action<T>, Action<T>>();
        return EventWaiter.WaitAsync<T>(
            accept =>
            {
                Action<T> filter = value =>
                {
                    if (predicate(value))
                    {
                        accept(value);
                    }
                };
                handlers[accept] = filter;
                subscribe(filter);
            },
            accept => unsubscribe(handlers[accept]),
            action,
            timeout,
            description,
            cancellationToken);
    }

    // ----- Routing -----

    /// <summary>
    /// Intercepts requests of every page, popup and service worker of the context whose URL matches the glob
    /// (<c>**</c> any characters, <c>*</c> any but <c>/</c>, <c>{a,b}</c> alternatives). Routes of a page run before
    /// those of its context, and the newest route first. The browser cache is off while there are routes.
    /// Requests a service worker answers from its own cache are not seen.
    /// </summary>
    public Task RouteAsync(string urlGlob, Func<Route, Task> handler, RouteOptions? options = null, CancellationToken cancellationToken = default) =>
        AddRouteAsync(UrlMatcher.From(ResolveGlob(urlGlob)), handler, options, cancellationToken);

    public Task RouteAsync(Regex url, Func<Route, Task> handler, RouteOptions? options = null, CancellationToken cancellationToken = default) =>
        AddRouteAsync(UrlMatcher.From(url), handler, options, cancellationToken);

    public Task RouteAsync(Func<string, bool> url, Func<Route, Task> handler, RouteOptions? options = null, CancellationToken cancellationToken = default) =>
        AddRouteAsync(UrlMatcher.From(url), handler, options, cancellationToken);

    /// <summary>Removes the routes registered with this pattern, or only the one with this handler.</summary>
    public Task UnrouteAsync(string urlGlob, Func<Route, Task>? handler = null) => RemoveRoutesAsync(ResolveGlob(urlGlob), handler);

    public Task UnrouteAsync(Regex url, Func<Route, Task>? handler = null) => RemoveRoutesAsync(url, handler);

    public Task UnrouteAsync(Func<string, bool> url, Func<Route, Task>? handler = null) => RemoveRoutesAsync(url, handler);

    public Task UnrouteAllAsync() => RemoveRoutesAsync(null, null);

    private Task AddRouteAsync(UrlMatcher matcher, Func<Route, Task> handler, RouteOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (Volatile.Read(ref _closed) == 1)
        {
            throw new TargetClosedException("Cannot add a route: the context is closed.");
        }

        _routes.Add(matcher, handler, options?.Times);
        return UpdateInterceptionAsync().WaitAsync(cancellationToken);
    }

    private Task RemoveRoutesAsync(object? pattern, Func<Route, Task>? handler)
    {
        _routes.Remove(pattern, handler);
        return UpdateInterceptionAsync();
    }

    private Task UpdateInterceptionAsync()
    {
        NetworkManager[] managers;
        lock (_pages)
        {
            managers = _attached.Values.Select(p => p.Network).Concat(_serviceWorkerNetworks.Values).ToArray();
        }

        return Task.WhenAll(managers.Select(m => m.UpdateInterceptionAsync()));
    }

    /// <summary>The routes that apply to a URL, in the order they run.</summary>
    internal IReadOnlyList<RouteTable.Entry> RoutesFor(Page? page, string url)
    {
        var routes = new List<RouteTable.Entry>();
        page?.Routes.Collect(url, routes);
        _routes.Collect(url, routes);
        return routes;
    }

    internal Task RunRoutesAsync(IReadOnlyList<RouteTable.Entry> routes, InterceptedRequest intercepted)
    {
        Task Run(int index, RouteContinueOptions overrides)
        {
            while (index < routes.Count && !routes[index].TryUse())
            {
                index++;
            }

            if (index == routes.Count)
            {
                return Route.ContinueAsync(intercepted, overrides, CancellationToken.None);
            }

            return Invoke(routes[index].Handler, new Route(intercepted, this, overrides, next => Run(index + 1, next)));
        }

        // Handlers run off the protocol receive loop.
        return Task.Run(() => Run(0, new RouteContinueOptions()));
    }

    private async Task Invoke(Func<Route, Task> handler, Route route)
    {
        try
        {
            await handler(route).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // A target that closed under the handler is not the handler's mistake.
            if (ex is not TargetClosedException)
            {
                var failure = new RouteFailure(route.Request, ex);
                Events.Post(() => EventWaiter.Raise(RouteHandlerFailed, failure));
            }

            if (!route.IsHandled)
            {
                await route.AbortAsync().ConfigureAwait(false);
            }
        }
    }

    // ----- Events -----

    internal void OnRequestStarted(Request request) => Events.Post(() =>
    {
        request.Page?.RaiseRequest(request);
        EventWaiter.RaiseEvent(Request, this, request);
    });

    internal void OnResponse(Response response) => Events.Post(() =>
    {
        response.Request.Page?.RaiseResponse(response);
        EventWaiter.RaiseEvent(Response, this, response);
    });

    internal void OnRequestEnded(Request request)
    {
        // Recorded at once: the body must be read before the page moves on.
        lock (_harSync)
        {
            _har?.Add(request);
        }

        Events.Post(() =>
        {
            if (request.Failure is null)
            {
                request.Page?.RaiseRequestFinished(request);
                EventWaiter.RaiseEvent(RequestFinished, this, request);
            }
            else
            {
                request.Page?.RaiseRequestFailed(request);
                EventWaiter.RaiseEvent(RequestFailed, this, request);
            }
        });
    }

    internal void OnWebSocket(Page? page, WebSocket socket) => Events.Post(() =>
    {
        page?.RaiseWebSocket(socket);
        EventWaiter.Raise(WebSocket, socket);
    });

    // ----- HAR -----

    /// <summary>
    /// Starts recording the requests of the context into an HTTP Archive, written by <see cref="StopHarAsync"/> or
    /// when the context closes.
    /// </summary>
    public void StartHar(string path, HarRecordOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        lock (_harSync)
        {
            if (_har is not null)
            {
                throw new WebwrightException("A HAR is already being recorded.");
            }

            _har = new HarRecorder(path, options ?? new HarRecordOptions(), Browser.Version);
        }
    }

    /// <summary>Stops recording and writes the file. Requests still in progress are left out.</summary>
    public Task StopHarAsync(CancellationToken cancellationToken = default)
    {
        HarRecorder? har;
        lock (_harSync)
        {
            har = _har;
            _har = null;
        }

        return har?.SaveAsync(cancellationToken) ?? Task.CompletedTask;
    }

    /// <summary>Playwright's name for <see cref="RouteFromHarAsync"/>.</summary>
    public Task RouteFromHARAsync(string path, RouteFromHarOptions? options = null, CancellationToken cancellationToken = default) =>
        RouteFromHarAsync(path, options, cancellationToken);

    /// <summary>Answers requests of the context from a recorded HTTP Archive.</summary>
    public async Task RouteFromHarAsync(string path, RouteFromHarOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (options?.Update == true)
        {
            throw new NotSupportedException("Updating a HAR file while routing is not supported. Record one with StartHarAsync.");
        }

        var replay = await HarReplay.LoadAsync(path, options ?? new RouteFromHarOptions(), cancellationToken).ConfigureAwait(false);
        await AddRouteAsync(replay.Matcher, replay.HandleAsync, null, cancellationToken).ConfigureAwait(false);
    }
}
