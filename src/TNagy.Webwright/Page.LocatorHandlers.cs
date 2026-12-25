namespace TNagy.Webwright;

/// <summary>Options for <see cref="Page.AddLocatorHandlerAsync"/>.</summary>
public sealed class LocatorHandlerOptions
{
    /// <summary>How many times the handler runs before it is removed. Null means it runs every time it is needed.</summary>
    public int? Times { get; set; }
}

/// <summary>
/// Handlers that clear obstacles, such as cookie banners, while an action waits. See <see cref="Page.AddLocatorHandlerAsync"/>.
/// </summary>
public sealed partial class Page
{
    private readonly List<LocatorHandler> _locatorHandlers = new();

    // Set while a handler runs, so that the actions a handler performs do not start handlers themselves.
    private static readonly AsyncLocal<bool> RunningLocatorHandler = new();

    /// <summary>
    /// While an action or assertion waits for its element and cannot proceed, runs <paramref name="handler"/> whenever
    /// <paramref name="locator"/> is visible, then retries. Use it for overlays that appear unpredictably, such as a
    /// cookie banner. The handler receives the matched element's locator and typically dismisses the overlay.
    /// </summary>
    public Task AddLocatorHandlerAsync(Locator locator, Func<Locator, Task> handler, LocatorHandlerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(locator);
        ArgumentNullException.ThrowIfNull(handler);
        if (locator.Page != this)
        {
            throw new ArgumentException("The locator belongs to another page.", nameof(locator));
        }

        if (options?.Times is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Times must be at least 1.");
        }

        lock (_locatorHandlers)
        {
            _locatorHandlers.Add(new LocatorHandler(locator, handler, options?.Times));
        }

        return Task.CompletedTask;
    }

    /// <summary>Removes the handlers added for a locator with the same description.</summary>
    public Task RemoveLocatorHandlerAsync(Locator locator)
    {
        ArgumentNullException.ThrowIfNull(locator);
        var description = locator.ToString();
        lock (_locatorHandlers)
        {
            _locatorHandlers.RemoveAll(h => h.Locator.ToString() == description);
        }

        return Task.CompletedTask;
    }

    /// <summary>Runs the handlers whose locator is visible now. True when one ran, so the caller should retry.</summary>
    internal async Task<bool> RunLocatorHandlersAsync(CancellationToken cancellationToken)
    {
        if (RunningLocatorHandler.Value)
        {
            return false;
        }

        LocatorHandler[] handlers;
        lock (_locatorHandlers)
        {
            handlers = _locatorHandlers.ToArray();
        }

        var ran = false;
        foreach (var handler in handlers)
        {
            bool visible;
            try
            {
                visible = await handler.Locator.IsVisibleAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (WebwrightException)
            {
                // Several matches or a frame in transit: not a case for this handler.
                continue;
            }

            if (!visible || !handler.TakeUse(this))
            {
                continue;
            }

            RunningLocatorHandler.Value = true;
            try
            {
                await handler.Handler(handler.Locator).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                RunningLocatorHandler.Value = false;
            }

            ran = true;
        }

        return ran;
    }

    private sealed class LocatorHandler(Locator locator, Func<Locator, Task> handler, int? times)
    {
        private int? _remaining = times;

        public Locator Locator { get; } = locator;

        public Func<Locator, Task> Handler { get; } = handler;

        /// <summary>Counts one run, removing the handler once its times are used up. False when none are left.</summary>
        public bool TakeUse(Page page)
        {
            lock (page._locatorHandlers)
            {
                if (_remaining is null)
                {
                    return true;
                }

                if (_remaining == 0)
                {
                    return false;
                }

                if (--_remaining == 0)
                {
                    page._locatorHandlers.Remove(this);
                }

                return true;
            }
        }
    }
}
