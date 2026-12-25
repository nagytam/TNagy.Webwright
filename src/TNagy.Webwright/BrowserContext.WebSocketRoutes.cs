using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

// Context-level WebSocket routes: each page of the context gets them, including pages opened later.
public sealed partial class BrowserContext
{
    // Guarded by _contextSocketRoutes.
    private readonly List<(Regex Pattern, Action<WebSocketRoute> Handler)> _contextSocketRoutes = new();

    /// <summary>
    /// Mocks WebSockets that any page of the context opens, whose URL matches the glob. Applies to pages that already
    /// exist and to pages opened later. <paramref name="handler"/> runs for each new connection.
    /// </summary>
    public async Task RouteWebSocketAsync(string urlGlob, Action<WebSocketRoute> handler, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(urlGlob);
        await AddContextSocketRouteAsync(UrlMatcher.GlobToRegex(ResolveGlob(urlGlob)), handler, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc cref="RouteWebSocketAsync(string, Action{WebSocketRoute}, CancellationToken)"/>
    public async Task RouteWebSocketAsync(Regex url, Action<WebSocketRoute> handler, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        await AddContextSocketRouteAsync(url, handler, cancellationToken).ConfigureAwait(false);
    }

    private async Task AddContextSocketRouteAsync(Regex pattern, Action<WebSocketRoute> handler, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_contextSocketRoutes)
        {
            _contextSocketRoutes.Add((pattern, handler));
        }

        await Task.WhenAll(AttachedPages().Select(page => page.RouteWebSocketAsync(pattern, handler, cancellationToken)))
            .ConfigureAwait(false);
    }

    /// <summary>Applies the context's WebSocket routes to a page that is being attached.</summary>
    private async Task ApplyContextSocketRoutesAsync(Page page, CancellationToken cancellationToken = default)
    {
        (Regex Pattern, Action<WebSocketRoute> Handler)[] routes;
        lock (_contextSocketRoutes)
        {
            routes = _contextSocketRoutes.ToArray();
        }

        foreach (var (pattern, handler) in routes)
        {
            await page.RouteWebSocketAsync(pattern, handler, cancellationToken).ConfigureAwait(false);
        }
    }
}
