using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;
using System.Text.RegularExpressions;

namespace TNagy.Webwright;

/// <summary>A browser tab. Navigate it, query it with <see cref="Locator(string)"/>, and drive it with the keyboard and mouse.</summary>
public sealed partial class Page : ILocatorScope, IPage
{
    private readonly object _sync = new();
    // Delivers the page's events one at a time and in the order the browser reported them.
    private readonly EventQueue _events = new();
    private readonly HashSet<string> _seenLifecycle = new();
    private readonly List<LifecycleWaiter> _lifecycleWaiters = new();
    private readonly TaskCompletionSource _firstNavigation = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _mainFrameId;
    private string? _mainLoaderId;
    private BrowserNewContextOptions? _options;
    private bool _closed;

    internal Page(BrowserContext context, CdpSession session, string targetId)
    {
        Context = context;
        Session = session;
        TargetId = targetId;
        DefaultTimeout = context.DefaultTimeout;
        Keyboard = new Keyboard(this);
        Mouse = new Mouse(this);
        Tracing = new Tracing(this);
        Touchscreen = new Touchscreen(this);
        Accessibility = new AccessibilityInspector(this);
        Coverage = new Coverage(this);
        LocalStorage = new WebStorage(this, "window.localStorage");
        SessionStorage = new WebStorage(this, "window.sessionStorage");
        IndexedDb = new IndexedDb(this);
        ServiceWorkers = new ServiceWorkers(this);
        HeapProfiler = new HeapProfiler(this);
        Devices = new DeviceEmulation(this);
        Css = new CssInspector(this);
        Network = new NetworkManager(context, this, null);
        session.EventReceived += OnEvent;
    }

    /// <summary>Raised when the page is closed.</summary>
    public event EventHandler<Page>? Close;

    /// <summary>Raised when a JavaScript dialog opens. If nobody subscribes, dialogs are dismissed automatically.</summary>
    public event EventHandler<Dialog>? Dialog;

    /// <summary>
    /// Raised when the page calls a console method such as console.log. The page's console, error, frame and crash
    /// events are delivered one at a time and in order, off the protocol thread.
    /// </summary>
    public event EventHandler<ConsoleMessage>? Console;

    /// <summary>Raised for exceptions that the page's scripts, including those in its frames, did not catch.</summary>
    /// <summary>Raised for exceptions the page's scripts did not catch. The argument is the error's stack, or its
    /// "Name: message" text when there is no stack.</summary>
    public event EventHandler<string>? PageError;

    /// <summary>Raised when the renderer crashes. The page can only be closed afterwards.</summary>
    public event EventHandler<Page>? Crash;

    /// <summary>Raised when the page opens a window or tab, once it has committed its first document.</summary>
    public event EventHandler<Page>? Popup;

    /// <summary>The context the page belongs to.</summary>
    public BrowserContext Context { get; }

    /// <summary>The page that opened this one, or null when it was not opened by a page or the opener is closed.</summary>
    public Page? Opener => _opener is { IsClosed: false } opener ? opener : null;

    /// <summary>Whether the page's renderer has crashed.</summary>
    public bool IsCrashed { get; private set; }

    /// <summary>The page's keyboard.</summary>
    public Keyboard Keyboard { get; }

    /// <summary>The page's mouse.</summary>
    public Mouse Mouse { get; }

    /// <summary>Records raw Chrome traces of this page.</summary>
    public Tracing Tracing { get; }

    /// <summary>Touch gestures: tap, pinch and scroll. Enable touch emulation first with <see cref="Touchscreen.EnableAsync"/>.</summary>
    public Touchscreen Touchscreen { get; }

    /// <summary>Accessibility tree snapshots.</summary>
    public AccessibilityInspector Accessibility { get; }

    /// <summary>JavaScript and CSS coverage collection.</summary>
    public Coverage Coverage { get; }

    /// <summary>IndexedDB inspection and cleanup for the page origin.</summary>
    public IndexedDb IndexedDb { get; }

    /// <summary>Service worker registrations and their control.</summary>
    public ServiceWorkers ServiceWorkers { get; }

    /// <summary>Memory profiling: garbage collection, heap snapshots and sampling profiles.</summary>
    public HeapProfiler HeapProfiler { get; }

    /// <summary>Device emulation: geolocation, device orientation, sensor readings and Bluetooth.</summary>
    public DeviceEmulation Devices { get; }

    /// <summary>The page origin's <c>localStorage</c>.</summary>
    public WebStorage LocalStorage { get; }

    /// <summary>The page origin's <c>sessionStorage</c>.</summary>
    public WebStorage SessionStorage { get; }

    /// <summary>Default timeout in milliseconds for actions and navigations on this page.</summary>
    public double DefaultTimeout { get; private set; }

    /// <summary>The URL of the main frame as last reported by the browser.</summary>
    public string Url { get; private set; } = "about:blank";

    /// <summary>Whether the page has closed.</summary>
    public bool IsClosed
    {
        get
        {
            lock (_sync)
            {
                return _closed;
            }
        }
    }

    private Page? _opener;

    internal CdpSession Session { get; }

    internal string TargetId { get; }

    /// <summary>Sets <see cref="DefaultTimeout"/>, in milliseconds.</summary>
    public void SetDefaultTimeout(double milliseconds) => DefaultTimeout = milliseconds;

    // The size of the viewport scaled down to fit the recording size, which is the size of the frames Chrome sends.
    private static (int Width, int Height)? ExpectedVideoFrame(BrowserNewContextOptions options)
    {
        if (options.ViewportSize is not { } viewport || viewport.Width <= 0 || viewport.Height <= 0)
        {
            return null;
        }

        var box = options.RecordVideoSize ?? new ViewportSize(800, 800);
        var scale = Math.Min(1.0, Math.Min((double)box.Width / viewport.Width, (double)box.Height / viewport.Height));
        return ((int)Math.Round(viewport.Width * scale), (int)Math.Round(viewport.Height * scale));
    }

    // paused: false for a page that was running before the library attached to it.
    internal async Task InitializeAsync(BrowserNewContextOptions options, Page? opener, bool paused, CancellationToken cancellationToken)
    {
        _options = options;
        _opener = opener;

        // A popup stays paused until runIfWaitingForDebugger, so that the context options are in place before its
        // scripts run. The commands are sent without awaiting in between because some only answer after the resume.
        var tree = Session.SendAsync("Page.getFrameTree", null, cancellationToken);
        var setup = new List<Task>
        {
            Session.SendAsync("Page.enable", null, cancellationToken),
            tree,
            Session.SendAsync("Page.setLifecycleEventsEnabled", new { enabled = true }, cancellationToken),
            Session.SendAsync("Runtime.enable", null, cancellationToken),
            Session.SendAsync("Inspector.enable", null, cancellationToken),
            Session.SendAsync(
                "Page.addScriptToEvaluateOnNewDocument",
                new { source = Internal.PageScript.Source, runImmediately = true },
                cancellationToken),
            Session.SendAsync("Target.setAutoAttach", AutoAttach, cancellationToken),
        };
        setup.Add(Network.AttachAsync(Session, interceptable: true));
        InitializeEmulation(options);
        setup.AddRange(ApplyEmulation(Session, TargetKind.Page, cancellationToken));
        if (options.RecordVideoDir is { } videos)
        {
            Video = new Video(videos, ExpectedVideoFrame(options), options.RecordVideoFps ?? 25);
            Context.AddVideo(Video);
            var size = options.RecordVideoSize ?? new ViewportSize(800, 800);
            setup.Add(Session.SendAsync(
                "Page.startScreencast", new { format = "jpeg", quality = 80, maxWidth = size.Width, maxHeight = size.Height }, cancellationToken));
        }

        setup.Add(Session.SendAsync("Runtime.runIfWaitingForDebugger", null, cancellationToken));
        await Task.WhenAll(setup).ConfigureAwait(false);

        var frameTree = (await tree.ConfigureAwait(false)).GetProperty("frameTree");
        var frame = frameTree.GetProperty("frame");
        var url = frame.TryGetProperty("url", out var u) ? u.GetString() ?? "about:blank" : "about:blank";
        bool navigated;
        lock (_sync)
        {
            _mainFrameId = frame.GetProperty("id").GetString();
            navigated = _mainLoaderId is not null;
            if (!navigated)
            {
                _mainLoaderId = frame.TryGetProperty("loaderId", out var loader) ? loader.GetString() : null;
            }
        }

        if (!navigated)
        {
            AddFrameTree(Session, frameTree);
            Url = url.Length == 0 || url == ":" ? "about:blank" : url;
        }

        // ":" marks the initial empty document of a window that is about to navigate.
        if (paused && opener is not null && url is ":" or "")
        {
            try
            {
                await _firstNavigation.Task.WaitAsync(TimeSpan.FromMilliseconds(DefaultTimeout), cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Nothing was committed (for example a download); hand out the page as it is.
            }
        }
    }

    // ----- Navigation -----

    /// <summary>Navigates the page to <paramref name="url"/> and waits for the chosen lifecycle state.</summary>
    /// <returns>
    /// The response of the new document, after any redirects. Null when nothing was requested, as for a change of
    /// the URL fragment or about:blank.
    /// </returns>
    public Task<Response?> GotoAsync(string url, GotoOptions? options = null, CancellationToken cancellationToken = default) =>
        Traced.RunAsync(this, "goto", url, null, () => GotoCoreAsync(url, options, cancellationToken));

    private async Task<Response?> GotoCoreAsync(string url, GotoOptions? options, CancellationToken cancellationToken)
    {
        Response? result = null;
        options ??= new GotoOptions();
        url = Context.ResolveUrl(url);
        var timeout = options.Timeout ?? NavigationTimeout;
        await Waiter.WithTimeoutAsync(timeout, $"navigating to \"{url}\"", async ct =>
        {
            var response = await Session.SendAsync("Page.navigate", new { url }, ct).ConfigureAwait(false);
            if (response.TryGetProperty("errorText", out var errorText) && errorText.ValueKind == JsonValueKind.String)
            {
                throw new NavigationException($"Navigation to \"{url}\" failed: {errorText.GetString()}");
            }

            var loaderId = response.TryGetProperty("loaderId", out var loader) ? loader.GetString() : null;
            await WaitForLifecycleAfterNavigationAsync(loaderId, options.WaitUntil, ct).ConfigureAwait(false);
            result = await NavigationResponseAsync(loaderId, url.StartsWith("http", StringComparison.OrdinalIgnoreCase), ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>Navigates an iframe, see <see cref="Frame.GotoAsync"/>.</summary>
    internal async Task<Response?> NavigateFrameAsync(Frame frame, string url, GotoOptions? options, CancellationToken cancellationToken)
    {
        Response? result = null;
        options ??= new GotoOptions();
        url = Context.ResolveUrl(url);
        var timeout = options.Timeout ?? NavigationTimeout;
        await Waiter.WithTimeoutAsync(timeout, $"navigating frame to \"{url}\"", async ct =>
        {
            var response = await frame.Session.SendAsync("Page.navigate", new { url, frameId = frame.Id }, ct).ConfigureAwait(false);
            if (response.TryGetProperty("errorText", out var errorText) && errorText.ValueKind == JsonValueKind.String)
            {
                throw new NavigationException($"Navigation to \"{url}\" failed: {errorText.GetString()}");
            }

            var loaderId = response.TryGetProperty("loaderId", out var loader) ? loader.GetString() : null;
            await WaitForLifecycleAfterNavigationAsync(loaderId, options.WaitUntil, ct).ConfigureAwait(false);
            result = await NavigationResponseAsync(loaderId, url.StartsWith("http", StringComparison.OrdinalIgnoreCase), ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>Reloads the page and returns the response of the document.</summary>
    public Task<Response?> ReloadAsync(GotoOptions? options = null, CancellationToken cancellationToken = default) =>
        NavigateWithWaitAsync("reload", "Page.reload", new { }, options, cancellationToken);

    /// <summary>Goes back one history entry. The result is false when there is no previous entry.</summary>
    public async Task<HistoryNavigation> GoBackAsync(GotoOptions? options = null, CancellationToken cancellationToken = default)
    {
        var history = await Session.SendAsync("Page.getNavigationHistory", null, cancellationToken).ConfigureAwait(false);
        var index = history.GetProperty("currentIndex").GetInt32();
        if (index <= 0)
        {
            return new HistoryNavigation(false, null);
        }

        var entry = history.GetProperty("entries")[index - 1];
        var entryId = entry.GetProperty("id").GetInt32();
        var response = await NavigateWithWaitAsync("go back", "Page.navigateToHistoryEntry", new { entryId }, options, cancellationToken, entry.GetProperty("url").GetString()).ConfigureAwait(false);
        return new HistoryNavigation(true, response);
    }

    /// <summary>Goes forward one history entry. The result is false when there is no next entry.</summary>
    public async Task<HistoryNavigation> GoForwardAsync(GotoOptions? options = null, CancellationToken cancellationToken = default)
    {
        var history = await Session.SendAsync("Page.getNavigationHistory", null, cancellationToken).ConfigureAwait(false);
        var index = history.GetProperty("currentIndex").GetInt32();
        var entries = history.GetProperty("entries");
        if (index >= entries.GetArrayLength() - 1)
        {
            return new HistoryNavigation(false, null);
        }

        var entry = entries[index + 1];
        var entryId = entry.GetProperty("id").GetInt32();
        var response = await NavigateWithWaitAsync("go forward", "Page.navigateToHistoryEntry", new { entryId }, options, cancellationToken, entry.GetProperty("url").GetString()).ConfigureAwait(false);
        return new HistoryNavigation(true, response);
    }

    /// <summary>Replaces the document with the given HTML and waits for it to finish loading.</summary>
    public Task SetContentAsync(string html, GotoOptions? options = null, CancellationToken cancellationToken = default) =>
        Traced.RunAsync(this, "setContent", string.Empty, null, () => SetContentCoreAsync(html, options, cancellationToken));

    private async Task SetContentCoreAsync(string html, GotoOptions? options, CancellationToken cancellationToken)
    {
        options ??= new GotoOptions();
        string frameId;
        lock (_sync)
        {
            frameId = _mainFrameId ?? throw new WebwrightException("The page has no main frame yet.");
        }

        await Session.SendAsync("Page.setDocumentContent", new { frameId, html }, cancellationToken).ConfigureAwait(false);
        await WaitForFunctionAsync("document.readyState === 'complete'", new WaitForFunctionOptions { Timeout = options.Timeout }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Waits until the page reaches the given lifecycle state (load, DOMContentLoaded or networkidle).</summary>
    public async Task WaitForLoadStateAsync(WaitUntilState state = WaitUntilState.Load, double? timeout = null, CancellationToken cancellationToken = default)
    {
        var name = LifecycleName(state);
        if (name is null)
        {
            return;
        }

        var waiter = RegisterLifecycleWaiter(null, name);
        try
        {
            await Waiter.WithTimeoutAsync(timeout ?? DefaultTimeout, $"waiting for load state \"{state}\"", async ct =>
            {
                if (await HasReachedAsync(state, name, ct).ConfigureAwait(false))
                {
                    return;
                }

                await AwaitWaiterAsync(waiter, ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            RemoveWaiter(waiter);
        }
    }

    /// <summary>Whether the current document is already in the state, as far as can be told after the fact.</summary>
    private async Task<bool> HasReachedAsync(WaitUntilState state, string name, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            if (_mainLoaderId is not null && _seenLifecycle.Contains(LifecycleKey(_mainLoaderId, name)))
            {
                return true;
            }
        }

        // Documents such as an untouched about:blank popup report no lifecycle events.
        return state != WaitUntilState.NetworkIdle && await EvaluateAsync<bool>(
            state == WaitUntilState.Load ? "document.readyState === 'complete'" : "document.readyState !== 'loading'",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Waits until the URL equals <paramref name="url"/> exactly.</summary>
    public Task WaitForUrlAsync(string url, double? timeout = null, CancellationToken cancellationToken = default) =>
        WaitForUrlAsync(candidate => candidate == Context.ResolveUrl(url), $"waiting for URL \"{url}\"", timeout, cancellationToken);

    /// <summary>Waits until the URL matches <paramref name="url"/>.</summary>
    public Task WaitForUrlAsync(Regex url, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        return WaitForUrlAsync(url.IsMatch, $"waiting for URL matching {url}", timeout, cancellationToken);
    }

    /// <summary>Waits until a predicate returns true for the current URL.</summary>
    public Task WaitForUrlAsync(Func<string, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default) =>
        WaitForUrlAsync(predicate, "waiting for URL predicate", timeout, cancellationToken);

    private Task WaitForUrlAsync(Func<string, bool> predicate, string description, double? timeout, CancellationToken cancellationToken) =>
        Waiter.PollAsync(
            _ => Task.FromResult(predicate(Url) ? Attempt<bool>.Done(true) : Attempt<bool>.Pending($"URL is \"{Url}\"")),
            timeout ?? DefaultTimeout,
            description,
            cancellationToken);

    // ----- Content and evaluation -----

    /// <summary>The title of the document.</summary>
    public async Task<string> TitleAsync(CancellationToken cancellationToken = default) =>
        await EvaluateAsync<string>("document.title", cancellationToken).ConfigureAwait(false) ?? string.Empty;

    /// <summary>The full serialized HTML of the document.</summary>
    public async Task<string> ContentAsync(CancellationToken cancellationToken = default) =>
        await EvaluateAsync<string>(
            "(document.doctype ? '<!DOCTYPE html>' : '') + document.documentElement.outerHTML",
            cancellationToken).ConfigureAwait(false) ?? string.Empty;

    /// <summary>
    /// Evaluates a JavaScript expression in the page and returns its JSON-serializable result. When the expression
    /// is a function, it is called and its result returned.
    /// </summary>
    public Task<T?> EvaluateAsync<T>(string expression, CancellationToken cancellationToken = default) =>
        MainFrame.EvaluateAsync<T>(expression, cancellationToken);

    /// <summary>
    /// Like <see cref="EvaluateAsync{T}(string, CancellationToken)"/>, passing <paramref name="arg"/> to the function.
    /// The argument is any JSON-serializable value and may contain <see cref="JSHandle"/>s.
    /// </summary>
    public Task<T?> EvaluateAsync<T>(string expression, object? arg, CancellationToken cancellationToken = default) =>
        MainFrame.EvaluateAsync<T>(expression, arg, cancellationToken);

    /// <summary>
    /// Evaluates like <see cref="EvaluateAsync{T}(string, object?, CancellationToken)"/>, but returns a reference to the
    /// result instead of a copy. Elements come back as <see cref="ElementHandle"/>.
    /// </summary>
    public Task<JSHandle> EvaluateHandleAsync(string expression, object? arg = null, CancellationToken cancellationToken = default) =>
        MainFrame.EvaluateHandleAsync(expression, arg, cancellationToken);

    /// <summary>
    /// Waits until a JavaScript expression evaluates to a truthy value. When the expression is a function, it is
    /// called, and a promise is awaited: <c>"() =&gt; window.ready"</c> waits for <c>window.ready</c>.
    /// </summary>
    public Task WaitForFunctionAsync(string expression, WaitForFunctionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new WaitForFunctionOptions();
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        var wrapped = Script.AsPredicate(expression);
        return Waiter.PollAsync(async ct =>
        {
            var truthy = Json.ValueOf<bool>(await EvaluateRemoteAsync(wrapped, returnByValue: true, ct).ConfigureAwait(false));
            return truthy ? Attempt<bool>.Done(true) : Attempt<bool>.Pending("expression is falsy");
        }, options.Timeout ?? DefaultTimeout, $"waiting for function \"{expression}\"", cancellationToken);
    }

    // ----- Locators -----

    /// <summary>Creates a locator from a selector: CSS by default, or <c>css=</c>, <c>xpath=</c> (or a path starting with <c>//</c>), <c>text=</c>.</summary>
    public Locator Locator(string selector) => new(this, LocatorStep.ParseChain(selector, Context.Browser.Selectors.Engines));

    /// <summary>
    /// Finds the element with an aria reference such as "e2", as written by <see cref="AriaSnapshotMode.Ai"/> snapshots.
    /// References resolve in the main document, against the latest snapshot taken there; an element that has been
    /// removed no longer matches. Refs of iframe content are not produced.
    /// </summary>
    public Locator GetByRef(string @ref)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(@ref);
        return new Locator(this, [new LocatorStep("ref", @ref)]);
    }

    // The page methods that take a selector act on one element. A strict context fails when several match; otherwise the first is used.
    internal Locator Target(string selector) => Context.StrictSelectors ? Locator(selector) : Locator(selector).First;

    /// <inheritdoc/>
    public Locator GetByText(string text, bool exact = false) => Root().GetByText(text, exact);

    /// <inheritdoc/>
    public Locator GetByText(Regex text) => Root().GetByText(text);

    /// <inheritdoc/>
    public Locator GetByRole(string role, GetByRoleOptions? options = null) => Root().GetByRole(role, options);

    /// <inheritdoc/>
    public Locator GetByLabel(string text, bool exact = false) => Root().GetByLabel(text, exact);

    /// <inheritdoc/>
    public Locator GetByLabel(Regex text) => Root().GetByLabel(text);

    /// <inheritdoc/>
    public Locator GetByPlaceholder(string text, bool exact = false) => Root().GetByPlaceholder(text, exact);

    /// <inheritdoc/>
    public Locator GetByPlaceholder(Regex text) => Root().GetByPlaceholder(text);

    /// <inheritdoc/>
    public Locator GetByAltText(string text, bool exact = false) => Root().GetByAltText(text, exact);

    /// <inheritdoc/>
    public Locator GetByAltText(Regex text) => Root().GetByAltText(text);

    /// <inheritdoc/>
    public Locator GetByTestId(string testId) => Root().GetByTestId(testId);

    /// <inheritdoc/>
    public Locator GetByTestId(Regex testId) => Root().GetByTestId(testId);

    /// <inheritdoc/>
    public Locator GetByTitle(string text, bool exact = false) => Root().GetByTitle(text, exact);

    /// <inheritdoc/>
    public Locator GetByTitle(Regex text) => Root().GetByTitle(text);

    /// <summary>Drags the element matching <paramref name="source"/> onto the one matching <paramref name="target"/>.</summary>
    public Task DragAndDropAsync(string source, string target, DragOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(source).DragToAsync(Locator(target), options, cancellationToken);

    /// <inheritdoc cref="Locator.DispatchEventAsync"/>
    public Task DispatchEventAsync(string selector, string type, object? eventInit = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        Target(selector).DispatchEventAsync(type, eventInit, timeout, cancellationToken);

    // Convenience shortcuts that delegate to a CSS locator, mirroring Playwright's page.click(selector) family.

    /// <summary>Short for <c>Locator(selector).ClickAsync</c>.</summary>
    public Task ClickAsync(string selector, ClickOptions? options = null, CancellationToken cancellationToken = default) =>
        Target(selector).ClickAsync(options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).FillAsync</c>.</summary>
    public Task FillAsync(string selector, string value, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Target(selector).FillAsync(value, options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).TypeAsync</c>.</summary>
    public Task TypeAsync(string selector, string text, TypeOptions? options = null, CancellationToken cancellationToken = default) =>
        Target(selector).TypeAsync(text, options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).PressAsync</c>.</summary>
    public Task PressAsync(string selector, string key, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Target(selector).PressAsync(key, options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).HoverAsync</c>.</summary>
    public Task HoverAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Target(selector).HoverAsync(options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).CheckAsync</c>.</summary>
    public Task CheckAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Target(selector).CheckAsync(options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).UncheckAsync</c>.</summary>
    public Task UncheckAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Target(selector).UncheckAsync(options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).SelectOptionAsync</c>.</summary>
    public Task<IReadOnlyList<string>> SelectOptionAsync(string selector, params string[] values) => Target(selector).SelectOptionAsync(values);

    /// <summary>Short for <c>Locator(selector).SelectOptionAsync</c>.</summary>
    public Task<IReadOnlyList<string>> SelectOptionAsync(string selector, string[] values, CancellationToken cancellationToken) =>
        Target(selector).SelectOptionAsync(values, null, cancellationToken);

    /// <summary>Short for <c>Locator(selector).TextContentAsync</c>.</summary>
    public Task<string?> TextContentAsync(string selector, CancellationToken cancellationToken = default) =>
        Target(selector).TextContentAsync(null, cancellationToken);

    /// <summary>Short for <c>Locator(selector).InnerTextAsync</c>.</summary>
    public Task<string?> InnerTextAsync(string selector, CancellationToken cancellationToken = default) =>
        Target(selector).InnerTextAsync(null, cancellationToken);

    /// <summary>Short for <c>Locator(selector).IsVisibleAsync</c>.</summary>
    public Task<bool> IsVisibleAsync(string selector, CancellationToken cancellationToken = default) =>
        Target(selector).IsVisibleAsync(cancellationToken);

    /// <summary>Short for <c>Locator(selector).WaitForAsync</c>.</summary>
    public Task WaitForSelectorAsync(string selector, WaitForOptions? options = null, CancellationToken cancellationToken = default) =>
        Target(selector).WaitForAsync(options, cancellationToken);

    private Locator Root() => new(this, Array.Empty<LocatorStep>());

    // ----- Network, CPU and performance -----

    /// <summary>Attaches a virtual FIDO authenticator (passkeys, security keys) to this page.</summary>
    public Task<VirtualAuthenticator> AddVirtualAuthenticatorAsync(VirtualAuthenticatorOptions? options = null, CancellationToken cancellationToken = default) =>
        VirtualAuthenticators.AddAsync(this, options ?? new VirtualAuthenticatorOptions(), cancellationToken);

    /// <summary>Returns counters such as Timestamp, JSHeapUsedSize, LayoutCount and TaskDuration.</summary>
    public Task<IReadOnlyDictionary<string, double>> GetPerformanceMetricsAsync(CancellationToken cancellationToken = default) =>
        PerformanceMetrics.ReadAsync(this, cancellationToken);

    // ----- Cookies -----

    /// <summary>Adds cookies to the page's browser context. Cookies without a domain or URL are scoped to the current page URL.</summary>
    public Task AddCookiesAsync(IEnumerable<Cookie> cookies, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cookies);
        var scoped = cookies.Select(cookie =>
        {
            if (cookie.Url is null && cookie.Domain is null && Url.StartsWith("http", StringComparison.Ordinal))
            {
                cookie.Url = Url;
            }

            return cookie;
        }).ToArray();
        return Context.AddCookiesAsync(scoped, cancellationToken);
    }

    /// <summary>Cookies that would be sent to the given URLs. With no URLs, uses the page's current URL.</summary>
    public async Task<IReadOnlyList<Cookie>> CookiesAsync(params string[] urls)
    {
        var targets = urls.Length == 0 ? new[] { Url } : urls;
        var uris = targets.Select(u => new Uri(u, UriKind.Absolute)).ToArray();
        var all = await Context.CookiesAsync().ConfigureAwait(false);
        return all.Where(cookie => uris.Any(uri => CookieMatcher.Matches(cookie, uri))).ToArray();
    }

    /// <summary>Removes every cookie from the page's browser context.</summary>
    public Task ClearCookiesAsync(CancellationToken cancellationToken = default) => Context.ClearCookiesAsync(cancellationToken);

    // ----- Popups -----

    /// <summary>Waits for the next popup. Call it before the action that opens the popup.</summary>
    public Task<Page> WaitForPopupAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        PopupWaiter(null, timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and returns the popup it opens.</summary>
    public Task<Page> RunAndWaitForPopupAsync(Func<Task> action, double? timeout = null, CancellationToken cancellationToken = default) =>
        PopupWaiter(action, timeout, cancellationToken);

    private Task<Page> PopupWaiter(Func<Task>? action, double? timeout, CancellationToken cancellationToken) =>
        EventWaiter.WaitEventAsync<Page>(
            h => Popup += h, h => Popup -= h, action, timeout ?? DefaultTimeout, "waiting for a popup", cancellationToken);

    internal void RaisePopup(Page popup) => EventWaiter.RaiseEvent(Popup, this, popup);

    // ----- Lifecycle -----

    /// <summary>Closes the page. Safe to call more than once.</summary>
    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        if (IsClosed)
        {
            await CloseOwnedContextAsync().ConfigureAwait(false);
            return;
        }

        try
        {
            await Session.Connection.SendAsync("Target.closeTarget", new { targetId = TargetId }, null, cancellationToken).ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The target is already gone.
        }

        MarkClosed();
        if (Video is { } video)
        {
            await video.FinishAsync().ConfigureAwait(false);
        }

        await CloseOwnedContextAsync().ConfigureAwait(false);
    }

    /// <summary>Set for the page of <see cref="Browser.NewPageAsync"/>.</summary>
    internal bool OwnsContext { get; set; }

    private Task CloseOwnedContextAsync() => OwnsContext && Context.Pages.Count == 0 ? Context.CloseAsync() : Task.CompletedTask;

    internal void MarkClosed()
    {
        lock (_sync)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
        }

        _firstNavigation.TrySetResult();
        CloseChildTargets();
        Network.Close();

        // The browser may never answer what it is still working on. A crash has already said why.
        if (!IsCrashed)
        {
            Session.Abort(command => new TargetClosedException($"Cannot complete \"{command}\": the page is closed."));
        }

        Session.Dispose();
        _ = Video?.FinishAsync();
        Close?.Invoke(this, this);
    }

    internal async Task<JsonElement> EvaluateRemoteAsync(string expression, bool returnByValue, CancellationToken cancellationToken, bool userGesture = false)
    {
        var response = await Session.SendAsync("Runtime.evaluate",
            new { expression, returnByValue, awaitPromise = true, userGesture },
            cancellationToken).ConfigureAwait(false);
        if (response.TryGetProperty("exceptionDetails", out var details))
        {
            throw new EvaluationException(DescribeException(details));
        }

        return response.GetProperty("result").Clone();
    }

    internal Task<JsonElement> CallFunctionAsync(string objectId, string functionDeclaration, IReadOnlyList<object?> arguments, bool returnByValue, CancellationToken cancellationToken) =>
        CallFunctionAsync(Session, objectId, functionDeclaration, arguments, returnByValue, cancellationToken);

    internal static async Task<JsonElement> CallFunctionAsync(CdpSession session, string objectId, string functionDeclaration, IReadOnlyList<object?> arguments, bool returnByValue, CancellationToken cancellationToken)
    {
        var encoded = arguments
            .Select(argument => argument is RemoteRef reference
                ? (object)new { objectId = reference.ObjectId }
                : new { value = argument })
            .ToArray();
        var response = await session.SendAsync(
            "Runtime.callFunctionOn",
            new { objectId, functionDeclaration, arguments = encoded, returnByValue, awaitPromise = true },
            cancellationToken).ConfigureAwait(false);
        if (response.TryGetProperty("exceptionDetails", out var details))
        {
            throw new EvaluationException(DescribeException(details));
        }

        return response.GetProperty("result").Clone();
    }

    /// <summary>A reference to a remote DOM object, passed back into the page as an argument.</summary>
    internal sealed record RemoteRef(string ObjectId);

    // ----- Event plumbing -----

    private void OnEvent(string method, JsonElement parameters)
    {
        OnFrameEvent(Session, method, parameters);
        OnScriptEvent(Session, method, parameters);
        switch (method)
        {
            case "Page.screencastFrame":
            {
                var picture = parameters.GetProperty("data").GetString()!;
                var jpeg = Convert.FromBase64String(picture);
                Video?.AddFrame(jpeg);
                Context.Tracing.Session?.OnFrame(this, picture);
                RaiseScreencastFrame(ScreencastFrameOf(jpeg, parameters));
                var frameNumber = parameters.GetProperty("sessionId").GetInt32();
                var acknowledged = Session.SendAsync("Page.screencastFrameAck", new { sessionId = frameNumber });
                _ = acknowledged.ContinueWith(static t => t.Exception, TaskScheduler.Default);
                break;
            }
            case "Page.frameNavigated":
            {
                var frame = parameters.GetProperty("frame");
                if (!frame.TryGetProperty("parentId", out _))
                {
                    Url = frame.GetProperty("url").GetString() ?? Url;
                    lock (_sync)
                    {
                        _mainFrameId = frame.GetProperty("id").GetString();
                        _mainLoaderId = frame.TryGetProperty("loaderId", out var loader) ? loader.GetString() : null;
                    }

                    _firstNavigation.TrySetResult();
                    Context.Recorder?.OnNavigated(this, Url);
                }

                break;
            }
            case "Page.navigatedWithinDocument":
            {
                var frameId = parameters.GetProperty("frameId").GetString();
                if (frameId == MainFrameId())
                {
                    Url = parameters.GetProperty("url").GetString() ?? Url;
                }

                break;
            }
            case "Page.lifecycleEvent":
            {
                // Iframes in this process report too, so frame navigations can wait for their load state.
                OnLifecycle(
                    parameters.GetProperty("loaderId").GetString() ?? string.Empty,
                    parameters.GetProperty("name").GetString() ?? string.Empty,
                    parameters.GetProperty("frameId").GetString() == MainFrameId());

                break;
            }
            case "Inspector.targetCrashed":
            {
                IsCrashed = true;
                Session.Abort(command => new TargetClosedException($"Cannot complete \"{command}\": the page crashed."));
                CloseChildTargets();
                Post(Crash, this);
                break;
            }
        }
    }

    /// <summary>Events that the main session and the sessions of cross-site frames share.</summary>
    private void OnScriptEvent(CdpSession session, string method, JsonElement parameters)
    {
        switch (method)
        {
            case "Target.attachedToTarget":
                OnAttachedToTarget(session, parameters);
                break;
            case "Target.detachedFromTarget":
                OnDetachedFromTarget(parameters);
                break;
            case "Runtime.bindingCalled":
                OnBindingCalled(session, parameters);
                break;
            case "Page.fileChooserOpened":
                OnFileChooserOpened(session, parameters);
                break;
            case "Page.javascriptDialogOpening":
            {
                var dialog = new Dialog(
                    session,
                    this,
                    parameters.GetProperty("type").GetString() ?? "alert",
                    parameters.GetProperty("message").GetString() ?? string.Empty,
                    parameters.TryGetProperty("defaultPrompt", out var prompt) ? prompt.GetString() : null);
                _openDialog = dialog;
                var handler = Dialog;
                if (handler is null && !Context.HasDialogListener)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await dialog.DismissAsync().ConfigureAwait(false);
                        }
                        catch (WebwrightException)
                        {
                            // The page closed before the dialog was handled.
                        }
                    });
                }
                else
                {
                    _ = Task.Run(() => { handler?.Invoke(this, dialog); Context.RaiseDialog(this, dialog); });
                }

                break;
            }
            case "Page.javascriptDialogClosed":
            {
                var closed = _openDialog;
                _openDialog = null;
                if (closed is not null)
                {
                    _events.Post(() =>
                    {
                        EventWaiter.RaiseEvent(DialogClosed, this, closed);
                        Context.RaiseDialogClosed(closed);
                    });
                }

                break;
            }
            case "Runtime.consoleAPICalled":
            {
                if (Context.Tracing.Session is { } trace)
                {
                    var traced = ParseConsoleMessage(parameters);
                    trace.OnConsole(this, traced.Type, traced.Text);
                }

                var message = ParseConsoleMessage(parameters, this, MainFrame.Session, MainFrame);
                RecordConsole(message);
                if (Console is { } handler)
                {
                    _events.Post(() => handler(this, message));
                }

                Context.OnPageConsole(message);

                break;
            }
            case "Runtime.exceptionThrown":
            {
                if (Context.Tracing.Session is { } tracing)
                {
                    tracing.OnConsole(this, "pageerror", DescribeException(parameters.GetProperty("exceptionDetails")));
                }

                var text = TNagy.Webwright.PageError.Parse(parameters).ToString();
                RecordPageError(text);
                _events.Post(() => Context.RaiseWebError(this, text));
                if (PageError is { } handler)
                {
                    _events.Post(() => handler(this, text));
                }

                break;
            }
        }
    }

    internal static ConsoleMessage ParseConsoleMessage(JsonElement parameters, Page? page = null, CdpSession? session = null, Frame? scope = null, Worker? worker = null)
    {
        ConsoleLocation? location = null;
        if (parameters.TryGetProperty("stackTrace", out var trace)
            && trace.TryGetProperty("callFrames", out var frames)
            && frames.GetArrayLength() > 0)
        {
            var frame = frames[0];
            location = new ConsoleLocation(
                frame.GetProperty("url").GetString() ?? string.Empty,
                frame.GetProperty("lineNumber").GetInt32(),
                frame.GetProperty("columnNumber").GetInt32());
        }

        var timestamp = parameters.TryGetProperty("timestamp", out var time) && time.ValueKind == JsonValueKind.Number
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)time.GetDouble()).UtcDateTime
            : DateTime.UtcNow;
        return new(
            parameters.GetProperty("type").GetString() ?? "log",
            string.Join(" ", parameters.GetProperty("args").EnumerateArray().Select(DescribeArgument)))
        {
            Location = location,
            Timestamp = timestamp,
            Page = page,
            Worker = worker,
            Args = session is null
                ? []
                : parameters.GetProperty("args").EnumerateArray().Select(argument => JSHandle.Wrap(session, scope, argument.Clone())).ToList(),
        };
    }

    private static string DescribeArgument(JsonElement argument)
    {
        if (argument.TryGetProperty("value", out var value))
        {
            return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.GetRawText();
        }

        return argument.TryGetProperty("description", out var description) ? description.GetString() ?? string.Empty : string.Empty;
    }

    internal static string DescribeException(JsonElement details)
    {
        if (details.TryGetProperty("exception", out var exception) && exception.TryGetProperty("description", out var description))
        {
            return description.GetString() ?? "JavaScript exception";
        }

        return details.TryGetProperty("text", out var text) ? text.GetString() ?? "JavaScript exception" : "JavaScript exception";
    }

    private string? MainFrameId()
    {
        lock (_sync)
        {
            return _mainFrameId;
        }
    }

    // historyUrl: the URL of the history entry navigated to, when going back or forward.
    private Task<Response?> NavigateWithWaitAsync(string description, string method, object parameters, GotoOptions? options, CancellationToken cancellationToken, string? historyUrl = null) =>
        Traced.RunAsync(this, description, historyUrl ?? Url, null, () => NavigateAsync(description, method, parameters, options, cancellationToken, historyUrl));

    private async Task<Response?> NavigateAsync(string description, string method, object parameters, GotoOptions? options, CancellationToken cancellationToken, string? historyUrl)
    {
        options ??= new GotoOptions();
        Response? response = null;
        await Waiter.WithTimeoutAsync(options.Timeout ?? DefaultTimeout, $"waiting to {description}", async ct =>
        {
            // History navigations can be served from the back-forward cache, which emits no load event.
            // Waiting for the main-frame commit works for both reloads and history navigations.
            var committed = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var withinDocument = false;
            void OnEvent(string method, JsonElement parameters)
            {
                // Entries made by history.pushState or a fragment change the URL without committing a document.
                if (method == "Page.navigatedWithinDocument"
                    && parameters.GetProperty("frameId").GetString() == MainFrameId()
                    && parameters.GetProperty("url").GetString() == historyUrl)
                {
                    withinDocument = true;
                    committed.TrySetResult(null);
                }
                else if (method == "Page.frameNavigated" && !parameters.GetProperty("frame").TryGetProperty("parentId", out _))
                {
                    // A page restored from the back-forward cache makes no request.
                    var restored = parameters.TryGetProperty("type", out var type) && type.GetString() == "BackForwardCacheRestore";
                    var frame = parameters.GetProperty("frame");
                    committed.TrySetResult(!restored && frame.TryGetProperty("loaderId", out var loader) ? loader.GetString() : null);
                }
            }

            string? loaderId;
            Session.EventReceived += OnEvent;
            try
            {
                await Session.SendAsync(method, parameters, ct).ConfigureAwait(false);
                loaderId = await committed.Task.WaitAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                Session.EventReceived -= OnEvent;
            }

            if (withinDocument)
            {
                return;
            }

            if (options.WaitUntil != WaitUntilState.Commit)
            {
                await WaitForFunctionAsync("document.readyState === 'complete'", new WaitForFunctionOptions { Timeout = options.Timeout }, ct).ConfigureAwait(false);
            }

            response = await NavigationResponseAsync(loaderId, Url.StartsWith("http", StringComparison.OrdinalIgnoreCase), ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return response;
    }

    private static string? LifecycleName(WaitUntilState state) => state switch
    {
        WaitUntilState.Commit => null,
        WaitUntilState.DOMContentLoaded => "DOMContentLoaded",
        WaitUntilState.Load => "load",
        WaitUntilState.NetworkIdle => "networkIdle",
        _ => "load",
    };

    internal async Task WaitForLifecycleAfterNavigationAsync(string? loaderId, WaitUntilState state, CancellationToken cancellationToken)
    {
        var name = LifecycleName(state);
        if (loaderId is null || name is null)
        {
            return;
        }

        var waiter = RegisterLifecycleWaiter(loaderId, name);
        try
        {
            await AwaitWaiterAsync(waiter, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            RemoveWaiter(waiter);
        }
    }

    private LifecycleWaiter RegisterLifecycleWaiter(string? loaderId, string name)
    {
        var waiter = new LifecycleWaiter(loaderId, name);
        lock (_sync)
        {
            if (loaderId is not null && _seenLifecycle.Contains(LifecycleKey(loaderId, name)))
            {
                waiter.Completion.TrySetResult();
            }
            else
            {
                _lifecycleWaiters.Add(waiter);
            }
        }

        return waiter;
    }

    private void RemoveWaiter(LifecycleWaiter waiter)
    {
        lock (_sync)
        {
            _lifecycleWaiters.Remove(waiter);
        }
    }

    private static async Task AwaitWaiterAsync(LifecycleWaiter waiter, CancellationToken cancellationToken) =>
        await waiter.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

    private void OnLifecycle(string loaderId, string name, bool mainFrame)
    {
        if (mainFrame)
        {
            RaiseLifecycleEvent(name);
        }

        lock (_sync)
        {
            _seenLifecycle.Add(LifecycleKey(loaderId, name));
            foreach (var waiter in _lifecycleWaiters.ToArray())
            {
                if (waiter.Name == name && (waiter.LoaderId is null || waiter.LoaderId == loaderId))
                {
                    waiter.Completion.TrySetResult();
                }
            }
        }
    }

    private static string LifecycleKey(string loaderId, string name) => loaderId + "|" + name;

    private sealed class LifecycleWaiter(string? loaderId, string name)
    {
        public string? LoaderId { get; } = loaderId;

        public string Name { get; } = name;

        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
