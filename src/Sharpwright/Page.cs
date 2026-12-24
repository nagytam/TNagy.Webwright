using System.Text.Json;
using Sharpwright.Internal;
using Sharpwright.Internal.Cdp;

namespace Sharpwright;

/// <summary>A browser tab. Navigate it, query it with <see cref="Locator(string)"/>, and drive it with the keyboard and mouse.</summary>
public sealed class Page
{
    private readonly object _sync = new();
    private readonly HashSet<string> _seenLifecycle = new();
    private readonly List<LifecycleWaiter> _lifecycleWaiters = new();
    private string? _mainFrameId;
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
        session.EventReceived += OnEvent;
    }

    /// <summary>Raised when the page is closed.</summary>
    public event Action? Closed;

    /// <summary>Raised when a JavaScript dialog opens. If nobody subscribes, dialogs are dismissed automatically.</summary>
    public event Action<Dialog>? DialogOpened;

    /// <summary>Raised when the page calls a console method such as console.log.</summary>
    public event Action<ConsoleMessage>? ConsoleMessageReceived;

    public BrowserContext Context { get; }

    public Keyboard Keyboard { get; }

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

    internal CdpSession Session { get; }

    internal string TargetId { get; }

    public void SetDefaultTimeout(double milliseconds) => DefaultTimeout = milliseconds;

    internal async Task InitializeAsync(BrowserNewContextOptions options, CancellationToken cancellationToken)
    {
        await Session.SendAsync("Page.enable", null, cancellationToken).ConfigureAwait(false);
        var tree = await Session.SendAsync("Page.getFrameTree", null, cancellationToken).ConfigureAwait(false);
        var frame = tree.GetProperty("frameTree").GetProperty("frame");
        lock (_sync)
        {
            _mainFrameId = frame.GetProperty("id").GetString();
        }

        Url = frame.TryGetProperty("url", out var url) ? url.GetString() ?? "about:blank" : "about:blank";
        await Session.SendAsync("Page.setLifecycleEventsEnabled", new { enabled = true }, cancellationToken).ConfigureAwait(false);
        await Session.SendAsync("Runtime.enable", null, cancellationToken).ConfigureAwait(false);
        await Session.SendAsync(
            "Page.addScriptToEvaluateOnNewDocument",
            new { source = Internal.PageScript.Source, runImmediately = true },
            cancellationToken).ConfigureAwait(false);

        if (options.ViewportSize is { } viewport)
        {
            await SetViewportSizeAsync(viewport, cancellationToken).ConfigureAwait(false);
        }

        if (options.UserAgent is { } userAgent)
        {
            await Session.SendAsync("Emulation.setUserAgentOverride", new { userAgent }, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Resizes the viewport.</summary>
    public Task SetViewportSizeAsync(ViewportSize size, CancellationToken cancellationToken = default) =>
        Session.SendAsync(
            "Emulation.setDeviceMetricsOverride",
            new { width = size.Width, height = size.Height, deviceScaleFactor = 1, mobile = false },
            cancellationToken);

    // ----- Navigation -----

    /// <summary>Navigates the page to <paramref name="url"/> and waits for the chosen lifecycle state.</summary>
    public async Task GotoAsync(string url, GotoOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new GotoOptions();
        var timeout = options.Timeout ?? DefaultTimeout;
        await Waiter.WithTimeoutAsync(timeout, $"navigating to \"{url}\"", async ct =>
        {
            var response = await Session.SendAsync("Page.navigate", new { url }, ct).ConfigureAwait(false);
            if (response.TryGetProperty("errorText", out var errorText) && errorText.ValueKind == JsonValueKind.String)
            {
                throw new NavigationException($"Navigation to \"{url}\" failed: {errorText.GetString()}");
            }

            var loaderId = response.TryGetProperty("loaderId", out var loader) ? loader.GetString() : null;
            await WaitForLifecycleAfterNavigationAsync(loaderId, options.WaitUntil, ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reloads the page.</summary>
    public Task ReloadAsync(GotoOptions? options = null, CancellationToken cancellationToken = default) =>
        NavigateWithWaitAsync("reload", "Page.reload", new { }, options, cancellationToken);

    /// <summary>Goes back one history entry. Returns false when there is no previous entry.</summary>
    public async Task<bool> GoBackAsync(GotoOptions? options = null, CancellationToken cancellationToken = default)
    {
        var history = await Session.SendAsync("Page.getNavigationHistory", null, cancellationToken).ConfigureAwait(false);
        var index = history.GetProperty("currentIndex").GetInt32();
        if (index <= 0)
        {
            return false;
        }

        var entryId = history.GetProperty("entries")[index - 1].GetProperty("id").GetInt32();
        await NavigateWithWaitAsync("go back", "Page.navigateToHistoryEntry", new { entryId }, options, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Goes forward one history entry. Returns false when there is no next entry.</summary>
    public async Task<bool> GoForwardAsync(GotoOptions? options = null, CancellationToken cancellationToken = default)
    {
        var history = await Session.SendAsync("Page.getNavigationHistory", null, cancellationToken).ConfigureAwait(false);
        var index = history.GetProperty("currentIndex").GetInt32();
        var entries = history.GetProperty("entries");
        if (index >= entries.GetArrayLength() - 1)
        {
            return false;
        }

        var entryId = entries[index + 1].GetProperty("id").GetInt32();
        await NavigateWithWaitAsync("go forward", "Page.navigateToHistoryEntry", new { entryId }, options, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Replaces the document with the given HTML and waits for it to finish loading.</summary>
    public async Task SetContentAsync(string html, GotoOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new GotoOptions();
        string frameId;
        lock (_sync)
        {
            frameId = _mainFrameId ?? throw new SharpwrightException("The page has no main frame yet.");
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
        await Waiter.WithTimeoutAsync(timeout ?? DefaultTimeout, $"waiting for load state \"{state}\"", ct => AwaitWaiterAsync(waiter, ct), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Waits until the URL equals <paramref name="url"/> exactly.</summary>
    public Task WaitForUrlAsync(string url, double? timeout = null, CancellationToken cancellationToken = default) =>
        WaitForUrlAsync(candidate => candidate == url, $"waiting for URL \"{url}\"", timeout, cancellationToken);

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

    public async Task<string> TitleAsync(CancellationToken cancellationToken = default) =>
        await EvaluateAsync<string>("document.title", cancellationToken).ConfigureAwait(false) ?? string.Empty;

    /// <summary>The full serialized HTML of the document.</summary>
    public async Task<string> ContentAsync(CancellationToken cancellationToken = default) =>
        await EvaluateAsync<string>(
            "(document.doctype ? '<!DOCTYPE html>' : '') + document.documentElement.outerHTML",
            cancellationToken).ConfigureAwait(false) ?? string.Empty;

    /// <summary>Evaluates a JavaScript expression in the page and returns its JSON-serializable result.</summary>
    public async Task<T?> EvaluateAsync<T>(string expression, CancellationToken cancellationToken = default)
    {
        var remote = await EvaluateRemoteAsync(expression, returnByValue: true, cancellationToken).ConfigureAwait(false);
        return Json.ValueOf<T>(remote);
    }

    /// <summary>Waits until a JavaScript expression evaluates to a truthy value.</summary>
    public Task WaitForFunctionAsync(string expression, WaitForFunctionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new WaitForFunctionOptions();
        var wrapped = $"!!({expression})";
        return Waiter.PollAsync(async ct =>
        {
            var truthy = await EvaluateAsync<bool>(wrapped, ct).ConfigureAwait(false);
            return truthy ? Attempt<bool>.Done(true) : Attempt<bool>.Pending("expression is falsy");
        }, options.Timeout ?? DefaultTimeout, $"waiting for function \"{expression}\"", cancellationToken);
    }

    /// <summary>Captures a PNG of the viewport, or of the whole page when <see cref="ScreenshotOptions.FullPage"/> is set.</summary>
    public async Task<byte[]> ScreenshotAsync(ScreenshotOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ScreenshotOptions();
        var bytes = await CaptureScreenshotAsync(null, options.FullPage, cancellationToken).ConfigureAwait(false);
        if (options.Path is { } path)
        {
            await File.WriteAllBytesAsync(path, bytes, cancellationToken).ConfigureAwait(false);
        }

        return bytes;
    }

    internal async Task<byte[]> CaptureScreenshotAsync(BoundingBox? clip, bool fullPage, CancellationToken cancellationToken)
    {
        object? clipArgument = clip is null ? null : new { x = clip.X, y = clip.Y, width = clip.Width, height = clip.Height, scale = 1 };
        var response = await Session.SendAsync(
            "Page.captureScreenshot",
            new { format = "png", clip = clipArgument, captureBeyondViewport = fullPage || clip is not null },
            cancellationToken).ConfigureAwait(false);
        return Convert.FromBase64String(response.GetProperty("data").GetString()!);
    }

    // ----- Locators -----

    /// <summary>Creates a locator from a selector: CSS by default, or <c>css=</c>, <c>xpath=</c> (or a path starting with <c>//</c>), <c>text=</c>.</summary>
    public Locator Locator(string selector) => new(this, [LocatorStep.ParseSelector(selector)]);

    public Locator GetByText(string text, bool exact = false) => Root().GetByText(text, exact);

    public Locator GetByRole(string role, GetByRoleOptions? options = null) => Root().GetByRole(role, options);

    public Locator GetByLabel(string text, bool exact = false) => Root().GetByLabel(text, exact);

    public Locator GetByPlaceholder(string text, bool exact = false) => Root().GetByPlaceholder(text, exact);

    public Locator GetByTestId(string testId) => Root().GetByTestId(testId);

    public Locator GetByTitle(string text, bool exact = false) => Root().GetByTitle(text, exact);

    // Convenience shortcuts that delegate to a CSS locator, mirroring Playwright's page.click(selector) family.

    public Task ClickAsync(string selector, ClickOptions? options = null) => Locator(selector).ClickAsync(options);

    public Task FillAsync(string selector, string value, ActionOptions? options = null) => Locator(selector).FillAsync(value, options);

    public Task TypeAsync(string selector, string text, TypeOptions? options = null) => Locator(selector).TypeAsync(text, options);

    public Task HoverAsync(string selector, ActionOptions? options = null) => Locator(selector).HoverAsync(options);

    public Task CheckAsync(string selector, ActionOptions? options = null) => Locator(selector).CheckAsync(options);

    public Task UncheckAsync(string selector, ActionOptions? options = null) => Locator(selector).UncheckAsync(options);

    public Task<IReadOnlyList<string>> SelectOptionAsync(string selector, params string[] values) => Locator(selector).SelectOptionAsync(values);

    public Task<string?> TextContentAsync(string selector) => Locator(selector).TextContentAsync();

    public Task<string?> InnerTextAsync(string selector) => Locator(selector).InnerTextAsync();

    public Task<bool> IsVisibleAsync(string selector) => Locator(selector).IsVisibleAsync();

    public Task WaitForSelectorAsync(string selector, WaitForOptions? options = null) => Locator(selector).WaitForAsync(options);

    private Locator Root() => new(this, Array.Empty<LocatorStep>());

    // ----- Network, CPU and performance -----

    /// <summary>Applies latency, throughput or offline simulation to this page's requests.</summary>
    public async Task EmulateNetworkConditionsAsync(NetworkConditions conditions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        await Session.SendAsync("Network.enable", null, cancellationToken).ConfigureAwait(false);
        await Session.SendAsync(
            "Network.emulateNetworkConditions",
            new
            {
                offline = conditions.Offline,
                latency = conditions.LatencyMs,
                downloadThroughput = conditions.DownloadBytesPerSecond,
                uploadThroughput = conditions.UploadBytesPerSecond,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Slows the CPU down by <paramref name="rate"/> (4 = four times slower). 1 disables throttling.</summary>
    public Task SetCpuThrottlingRateAsync(double rate, CancellationToken cancellationToken = default)
    {
        if (rate < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(rate), "The throttling rate must be at least 1.");
        }

        return Session.SendAsync("Emulation.setCPUThrottlingRate", new { rate }, cancellationToken);
    }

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

    // ----- Lifecycle -----

    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        if (IsClosed)
        {
            return;
        }

        try
        {
            await Session.Connection.SendAsync("Target.closeTarget", new { targetId = TargetId }, null, cancellationToken).ConfigureAwait(false);
        }
        catch (SharpwrightException)
        {
            // The target is already gone.
        }

        MarkClosed();
    }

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

        Session.Dispose();
        Closed?.Invoke();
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

    internal async Task<JsonElement> CallFunctionAsync(string objectId, string functionDeclaration, IReadOnlyList<object?> arguments, bool returnByValue, CancellationToken cancellationToken)
    {
        var encoded = arguments
            .Select(argument => argument is RemoteRef reference
                ? (object)new { objectId = reference.ObjectId }
                : new { value = argument })
            .ToArray();
        var response = await Session.SendAsync(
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
        switch (method)
        {
            case "Page.frameNavigated":
            {
                var frame = parameters.GetProperty("frame");
                if (!frame.TryGetProperty("parentId", out _))
                {
                    Url = frame.GetProperty("url").GetString() ?? Url;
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
                if (parameters.GetProperty("frameId").GetString() == MainFrameId())
                {
                    OnLifecycle(
                        parameters.GetProperty("loaderId").GetString() ?? string.Empty,
                        parameters.GetProperty("name").GetString() ?? string.Empty);
                }

                break;
            }
            case "Page.javascriptDialogOpening":
            {
                var dialog = new Dialog(
                    Session,
                    parameters.GetProperty("type").GetString() ?? "alert",
                    parameters.GetProperty("message").GetString() ?? string.Empty,
                    parameters.TryGetProperty("defaultPrompt", out var prompt) ? prompt.GetString() : null);
                var handler = DialogOpened;
                if (handler is null)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await dialog.DismissAsync().ConfigureAwait(false);
                        }
                        catch (SharpwrightException)
                        {
                            // The page closed before the dialog was handled.
                        }
                    });
                }
                else
                {
                    _ = Task.Run(() => handler(dialog));
                }

                break;
            }
            case "Runtime.consoleAPICalled":
            {
                var handler = ConsoleMessageReceived;
                if (handler is not null)
                {
                    var type = parameters.GetProperty("type").GetString() ?? "log";
                    var text = string.Join(" ", parameters.GetProperty("args").EnumerateArray().Select(DescribeArgument));
                    var message = new ConsoleMessage(type, text);
                    _ = Task.Run(() => handler(message));
                }

                break;
            }
        }
    }

    private static string DescribeArgument(JsonElement argument)
    {
        if (argument.TryGetProperty("value", out var value))
        {
            return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.GetRawText();
        }

        return argument.TryGetProperty("description", out var description) ? description.GetString() ?? string.Empty : string.Empty;
    }

    private static string DescribeException(JsonElement details)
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

    private async Task NavigateWithWaitAsync(string description, string method, object parameters, GotoOptions? options, CancellationToken cancellationToken)
    {
        options ??= new GotoOptions();
        await Waiter.WithTimeoutAsync(options.Timeout ?? DefaultTimeout, $"waiting to {description}", async ct =>
        {
            // History navigations can be served from the back-forward cache, which emits no load event.
            // Waiting for the main-frame commit works for both reloads and history navigations.
            var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnEvent(string method, JsonElement parameters)
            {
                if (method == "Page.frameNavigated" && !parameters.GetProperty("frame").TryGetProperty("parentId", out _))
                {
                    committed.TrySetResult();
                }
            }

            Session.EventReceived += OnEvent;
            try
            {
                await Session.SendAsync(method, parameters, ct).ConfigureAwait(false);
                await committed.Task.WaitAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                Session.EventReceived -= OnEvent;
            }

            if (options.WaitUntil != WaitUntilState.Commit)
            {
                await WaitForFunctionAsync("document.readyState === 'complete'", new WaitForFunctionOptions { Timeout = options.Timeout }, ct).ConfigureAwait(false);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    private static string? LifecycleName(WaitUntilState state) => state switch
    {
        WaitUntilState.Commit => null,
        WaitUntilState.DOMContentLoaded => "DOMContentLoaded",
        WaitUntilState.Load => "load",
        WaitUntilState.NetworkIdle => "networkIdle",
        _ => "load",
    };

    private async Task WaitForLifecycleAfterNavigationAsync(string? loaderId, WaitUntilState state, CancellationToken cancellationToken)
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

    private void OnLifecycle(string loaderId, string name)
    {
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
