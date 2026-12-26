using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

// Element queries, the console, error and request histories, waits for console messages and finished requests,
// and the events that the page raises for Playwright parity.
public sealed partial class Page
{
    // Playwright keeps the last 200 console messages and page errors.
    private const int HistoryLimit = 200;

    private readonly object _historySync = new();
    private readonly List<ConsoleMessage> _consoleHistory = new();
    private readonly List<string> _errorHistory = new();
    private readonly List<Request> _requestHistory = new();
    private double? _navigationTimeout;
    private Dialog? _openDialog;

    /// <summary>Raised when the page's load event fires for the main frame.</summary>
    public event EventHandler<Page>? Load;

    /// <summary>Raised when the page's DOMContentLoaded event fires for the main frame.</summary>
    public event EventHandler<Page>? DOMContentLoaded;

    /// <summary>Raised when a dialog is closed, by the page or by the library.</summary>
    public event EventHandler<Dialog>? DialogClosed;

    /// <summary>The frame with this name, or null.</summary>
    public Frame? Frame(string name) => FrameByName(name);

    /// <summary>The viewport the page was created with or last set, or null when it follows the window.</summary>
    public ViewportSize? ViewportSize => _viewport;

    /// <summary>The page that opened this one, or null.</summary>
    public Task<Page?> OpenerAsync() => Task.FromResult(Opener);

    /// <summary>
    /// Sets the timeout for <see cref="GotoAsync"/>, in milliseconds. Other operations keep <see cref="DefaultTimeout"/>.
    /// </summary>
    public void SetDefaultNavigationTimeout(double milliseconds) => _navigationTimeout = milliseconds;

    internal double NavigationTimeout => _navigationTimeout ?? Context.DefaultNavigationTimeout ?? DefaultTimeout;

    // ----- Element queries. Selectors are the locator syntax; the results are element handles. -----

    /// <summary>The first element matching the selector, or null when none matches. Does not wait.</summary>
    public Task<ElementHandle?> QuerySelectorAsync(string selector, CancellationToken cancellationToken = default) =>
        Target(selector).FirstElementOrNullAsync(cancellationToken);

    /// <summary>The elements matching the selector right now. Does not wait.</summary>
    public Task<IReadOnlyList<ElementHandle>> QuerySelectorAllAsync(string selector, CancellationToken cancellationToken = default) =>
        Target(selector).ElementHandlesAsync(cancellationToken);

    /// <summary>
    /// Runs <paramref name="expression"/> with the first element matching the selector as its first argument, and
    /// <paramref name="arg"/> as the second. Throws when nothing matches.
    /// </summary>
    public async Task<T?> EvalOnSelectorAsync<T>(string selector, string expression, object? arg = null, CancellationToken cancellationToken = default)
    {
        var element = await QuerySelectorAsync(selector, cancellationToken).ConfigureAwait(false)
            ?? throw new WebwrightException($"No element matches \"{selector}\".");
        await using (element)
        {
            return await element.EvaluateAsync<T>(expression, arg, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs <paramref name="expression"/> with the array of all elements matching the selector as its first argument,
    /// and <paramref name="arg"/> as the second.
    /// </summary>
    public async Task<T?> EvalOnSelectorAllAsync<T>(string selector, string expression, object? arg = null, CancellationToken cancellationToken = default)
    {
        await using var elements = await Target(selector).ElementArrayAsync(cancellationToken).ConfigureAwait(false);
        return await elements.EvaluateAsync<T>(expression, arg, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Captures the accessibility tree of the page's document.</summary>
    public Task<string> AriaSnapshotAsync(CancellationToken cancellationToken = default) =>
        Locator("html").AriaSnapshotAsync(null, cancellationToken);

    /// <summary>The ARIA snapshot of the page. <see cref="AriaSnapshotMode.Ai"/> adds element references, for <see cref="GetByRef"/>.</summary>
    public Task<string> AriaSnapshotAsync(AriaSnapshotMode mode, CancellationToken cancellationToken = default) =>
        Locator("html").AriaSnapshotAsync(mode, null, cancellationToken);

    /// <summary>The ARIA snapshot of the page as JSON. See <see cref="Locator.AriaSnapshotJSONAsync"/>.</summary>
    public Task<string> AriaSnapshotJSONAsync(PageAriaSnapshotJSONOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator("html").AriaSnapshotJSONAsync(
            options is null ? null : new LocatorAriaSnapshotJSONOptions { Boxes = options.Boxes, Depth = options.Depth, Mode = options.Mode, Timeout = options.Timeout },
            cancellationToken);

    // ----- Histories -----

    /// <summary>The console messages of the last 200 calls, oldest first.</summary>
    public Task<IReadOnlyList<ConsoleMessage>> ConsoleMessagesAsync(CancellationToken cancellationToken = default)
    {
        lock (_historySync)
        {
            return Task.FromResult<IReadOnlyList<ConsoleMessage>>(_consoleHistory.ToArray());
        }
    }

    /// <summary>The uncaught errors of the last 200, oldest first, in the form the <see cref="PageError"/> event passes.</summary>
    public Task<IReadOnlyList<string>> PageErrorsAsync(CancellationToken cancellationToken = default)
    {
        lock (_historySync)
        {
            return Task.FromResult<IReadOnlyList<string>>(_errorHistory.ToArray());
        }
    }

    /// <summary>Forgets the console messages kept by <see cref="ConsoleMessagesAsync"/>.</summary>
    public Task ClearConsoleMessagesAsync(CancellationToken cancellationToken = default)
    {
        lock (_historySync)
        {
            _consoleHistory.Clear();
        }

        return Task.CompletedTask;
    }

    /// <summary>Forgets the errors kept by <see cref="PageErrorsAsync"/>.</summary>
    public Task ClearPageErrorsAsync(CancellationToken cancellationToken = default)
    {
        lock (_historySync)
        {
            _errorHistory.Clear();
        }

        return Task.CompletedTask;
    }

    /// <summary>Every request the page has made. Kept for the life of the page, so long-lived pages grow.</summary>
    public Task<IReadOnlyList<Request>> RequestsAsync(CancellationToken cancellationToken = default)
    {
        lock (_historySync)
        {
            return Task.FromResult<IReadOnlyList<Request>>(_requestHistory.ToArray());
        }
    }

    internal void RecordConsole(ConsoleMessage message)
    {
        lock (_historySync)
        {
            _consoleHistory.Add(message);
            if (_consoleHistory.Count > HistoryLimit)
            {
                _consoleHistory.RemoveAt(0);
            }
        }
    }

    internal void RecordPageError(string error)
    {
        lock (_historySync)
        {
            _errorHistory.Add(error);
            if (_errorHistory.Count > HistoryLimit)
            {
                _errorHistory.RemoveAt(0);
            }
        }
    }

    internal void RecordRequest(Request request)
    {
        lock (_historySync)
        {
            _requestHistory.Add(request);
        }
    }

    // ----- Waits -----

    /// <summary>Waits for a console message that the predicate accepts (every message when null).</summary>
    public Task<ConsoleMessage> WaitForConsoleMessageAsync(Func<ConsoleMessage, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        ConsoleWaiter(predicate, null, timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and waits for a console message it causes.</summary>
    public Task<ConsoleMessage> RunAndWaitForConsoleMessageAsync(Func<Task> action, Func<ConsoleMessage, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return ConsoleWaiter(predicate, action, timeout, cancellationToken);
    }

    /// <summary>Waits for a request that the predicate accepts to finish (every request when null).</summary>
    public Task<Request> WaitForRequestFinishedAsync(Func<Request, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        RequestFinishedWaiter(predicate, null, timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and waits for a request it causes to finish.</summary>
    public Task<Request> RunAndWaitForRequestFinishedAsync(Func<Task> action, Func<Request, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return RequestFinishedWaiter(predicate, action, timeout, cancellationToken);
    }

    private Task<ConsoleMessage> ConsoleWaiter(Func<ConsoleMessage, bool>? predicate, Func<Task>? action, double? timeout, CancellationToken cancellationToken)
    {
        var (subscribe, unsubscribe) = EventWaiter.Adapt<ConsoleMessage>(h => Console += h, h => Console -= h);
        return BrowserContext.Matching(subscribe, unsubscribe, predicate ?? (_ => true), action, timeout ?? DefaultTimeout, "waiting for a console message", cancellationToken);
    }

    private Task<Request> RequestFinishedWaiter(Func<Request, bool>? predicate, Func<Task>? action, double? timeout, CancellationToken cancellationToken)
    {
        var (subscribe, unsubscribe) = EventWaiter.Adapt<Request>(h => RequestFinished += h, h => RequestFinished -= h);
        return BrowserContext.Matching(subscribe, unsubscribe, predicate ?? (_ => true), action, timeout ?? DefaultTimeout, "waiting for a finished request", cancellationToken);
    }

    // ----- Browser commands -----

    /// <summary>Asks the page's JavaScript engine to collect garbage.</summary>
    public async Task RequestGCAsync(CancellationToken cancellationToken = default) =>
        await Session.SendAsync("HeapProfiler.collectGarbage", null, cancellationToken).ConfigureAwait(false);

    /// <summary>Removes the element highlights that <c>Locator.HighlightAsync</c> shows.</summary>
    public async Task HideHighlightAsync(CancellationToken cancellationToken = default) =>
        await Session.SendAsync("Overlay.hideHighlight", null, cancellationToken).ConfigureAwait(false);

    // ----- Events -----

    internal void RaiseLifecycleEvent(string name)
    {
        if (name == "load")
        {
            _events.Post(() =>
            {
                EventWaiter.RaiseEvent(Load, this, this);
                Context.RaisePageLoad(this);
            });
        }
        else if (name == "DOMContentLoaded")
        {
            _events.Post(() => EventWaiter.RaiseEvent(DOMContentLoaded, this, this));
        }
    }
}
