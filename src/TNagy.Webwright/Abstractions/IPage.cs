using System.Text.RegularExpressions;

namespace TNagy.Webwright;

/// <summary>A page: navigation, content, scripts, input, and the elements on it. Elements are found with
/// <see cref="Locator(string)"/> and the <c>GetBy…</c> methods, which return <see cref="ILocator"/>.</summary>
public interface IPage
{
    /// <summary>The context this page belongs to.</summary>
    IBrowserContext Context { get; }

    /// <summary>The keyboard for this page.</summary>
    IKeyboard Keyboard { get; }

    /// <summary>The mouse for this page.</summary>
    IMouse Mouse { get; }

    /// <summary>The main frame of the page.</summary>
    IFrame MainFrame { get; }

    /// <summary>All frames of the page, including the main frame.</summary>
    IReadOnlyList<IFrame> Frames { get; }

    /// <summary>The current URL.</summary>
    string Url { get; }

    /// <summary>Whether the page has been closed.</summary>
    bool IsClosed { get; }

    /// <summary>Whether the renderer crashed.</summary>
    bool IsCrashed { get; }

    /// <summary>The default timeout for actions, in milliseconds.</summary>
    double DefaultTimeout { get; }

    /// <summary>Sets <see cref="DefaultTimeout"/>, in milliseconds.</summary>
    void SetDefaultTimeout(double milliseconds);

    /// <summary>Navigates to <paramref name="url"/>.</summary>
    Task<Response?> GotoAsync(string url, GotoOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Reloads the page.</summary>
    Task<Response?> ReloadAsync(GotoOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Replaces the page's content with <paramref name="html"/>.</summary>
    Task SetContentAsync(string html, GotoOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits until the page reaches the given load state.</summary>
    Task WaitForLoadStateAsync(WaitUntilState state = WaitUntilState.Load, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits until the URL equals <paramref name="url"/>.</summary>
    Task WaitForUrlAsync(string url, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>The document title.</summary>
    Task<string> TitleAsync(CancellationToken cancellationToken = default);

    /// <summary>The page's HTML.</summary>
    Task<string> ContentAsync(CancellationToken cancellationToken = default);

    /// <summary>Evaluates a JavaScript expression in the page and returns its value.</summary>
    Task<T?> EvaluateAsync<T>(string expression, CancellationToken cancellationToken = default);

    /// <summary>Evaluates a JavaScript function with an argument and returns its value.</summary>
    Task<T?> EvaluateAsync<T>(string expression, object? arg, CancellationToken cancellationToken = default);

    /// <summary>Elements matching a selector: CSS by default, or <c>css=</c>, <c>xpath=</c>, <c>text=</c>.</summary>
    ILocator Locator(string selector);

    /// <summary>Elements by their text.</summary>
    ILocator GetByText(string text, bool exact = false);

    /// <summary>Elements by their ARIA role.</summary>
    ILocator GetByRole(string role, GetByRoleOptions? options = null);

    /// <summary>Elements by their label.</summary>
    ILocator GetByLabel(string text, bool exact = false);

    /// <summary>Elements by their placeholder.</summary>
    ILocator GetByPlaceholder(string text, bool exact = false);

    /// <summary>Elements by their test id.</summary>
    ILocator GetByTestId(string testId);

    /// <summary>Elements by their title.</summary>
    ILocator GetByTitle(string text, bool exact = false);

    /// <summary>Clicks the first element matching <paramref name="selector"/>.</summary>
    Task ClickAsync(string selector, ClickOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Fills the first element matching <paramref name="selector"/>.</summary>
    Task FillAsync(string selector, string value, ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>The text content of the first element matching <paramref name="selector"/>.</summary>
    Task<string?> TextContentAsync(string selector, CancellationToken cancellationToken = default);

    /// <summary>Closes the page.</summary>
    Task CloseAsync(CancellationToken cancellationToken = default);

    /// <summary>Elements by their ARIA role.</summary>
    ILocator GetByRole(AriaRole role, GetByRoleOptions? options = null);

    /// <summary>Elements by their label, with options.</summary>
    ILocator GetByLabel(string text, GetByLabelOptions options);

    /// <summary>Evaluates a JavaScript expression in the page and returns its JSON value.</summary>
    Task<System.Text.Json.JsonElement?> EvaluateAsync(string expression, CancellationToken cancellationToken = default);

    /// <summary>Evaluates a JavaScript function with an argument in the page and returns its JSON value.</summary>
    Task<System.Text.Json.JsonElement?> EvaluateAsync(string expression, object? arg, CancellationToken cancellationToken = default);

    /// <summary>Mocks WebSockets this page opens whose URL matches the glob.</summary>
    Task RouteWebSocketAsync(string urlGlob, Action<WebSocketRoute> handler, CancellationToken cancellationToken = default);

    /// <summary>Mocks WebSockets this page opens whose URL matches the pattern.</summary>
    Task RouteWebSocketAsync(System.Text.RegularExpressions.Regex url, Action<WebSocketRoute> handler, CancellationToken cancellationToken = default);

    /// <summary>Raised for each console call the page makes, such as console.log.</summary>
    event EventHandler<ConsoleMessage>? Console;

    /// <summary>Raised for exceptions the page's scripts did not catch.</summary>
    event EventHandler<string>? PageError;

    /// <summary>
    /// Runs <paramref name="script"/> in every document and frame this page loads from now on, before the page's own
    /// scripts. Popups are not affected; see <see cref="BrowserContext.AddInitScriptAsync(string, CancellationToken)"/>.
    /// </summary>
    Task AddInitScriptAsync(string script, CancellationToken cancellationToken = default);

    /// <summary>
    /// While an action or assertion waits for its element and cannot proceed, runs <paramref name="handler"/> whenever
    /// <paramref name="locator"/> is visible, then retries. Use it for overlays that appear unpredictably, such as a
    /// cookie banner. The handler receives the matched element's locator and typically dismisses the overlay.
    /// </summary>
    Task AddLocatorHandlerAsync(ILocator locator, Func<ILocator, Task> handler, LocatorHandlerOptions? options = null);

    /// <inheritdoc cref="Frame.AddScriptTagAsync"/>
    Task<ElementHandle> AddScriptTagAsync(ScriptTagOptions options, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="Frame.AddStyleTagAsync"/>
    Task<ElementHandle> AddStyleTagAsync(StyleTagOptions options, CancellationToken cancellationToken = default);

    /// <summary>Makes HTTP requests from .NET that share the cookies of this page's context.</summary>
    ApiRequestContext ApiRequest { get; }

    /// <summary>Short for <c>Locator(selector).CheckAsync</c>.</summary>
    Task CheckAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>The clock of the page's context, see <see cref="BrowserContext.Clock"/>.</summary>
    Clock Clock { get; }

    /// <summary>Raised when the page is closed.</summary>
    event EventHandler<IPage>? Close;

    /// <summary>Raised when the renderer crashes. The page can only be closed afterwards.</summary>
    event EventHandler<IPage>? Crash;

    /// <summary>Raised when a JavaScript dialog opens. If nobody subscribes, dialogs are dismissed automatically.</summary>
    event EventHandler<Dialog>? Dialog;

    /// <inheritdoc cref="Locator.DispatchEventAsync"/>
    Task DispatchEventAsync(string selector, string type, object? eventInit = null, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Raised when the page starts a download. A download started by a link that opens a new tab is raised on the
    /// opener as well.
    /// </summary>
    event EventHandler<Download>? Download;

    /// <summary>Drags the element matching <paramref name="source"/> onto the one matching <paramref name="target"/>.</summary>
    Task DragAndDropAsync(string source, string target, DragOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Emulates the CSS media type and user preference media features.</summary>
    Task EmulateMediaAsync(EmulateMediaOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates like <see cref="EvaluateAsync{T}(string, object?, CancellationToken)"/>, but returns a reference to the
    /// result instead of a copy. Elements come back as <see cref="ElementHandle"/>.
    /// </summary>
    Task<JSHandle> EvaluateHandleAsync(string expression, object? arg = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Like <see cref="ExposeFunctionAsync"/>, for a callback whose first parameter is a <see cref="BindingSource"/>
    /// telling which frame called.
    /// </summary>
    Task ExposeBindingAsync(string name, Delegate callback, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a function <c>window[name]</c> that calls <paramref name="callback"/> and returns a promise of its result,
    /// in every frame of the page, now and after navigations. Arguments and results travel as JSON; the callback may
    /// be asynchronous.
    /// </summary>
    Task ExposeFunctionAsync(string name, Delegate callback, CancellationToken cancellationToken = default);

    /// <summary>
    /// Raised when the page opens a file picker. While there are subscribers the picker is not shown; answer with
    /// <see cref="TNagy.Webwright.FileChooser.SetFilesAsync(string, CancellationToken)"/>.
    /// </summary>
    event EventHandler<FileChooser>? FileChooser;

    /// <summary>Raised when an iframe is added to the page.</summary>
    event EventHandler<IFrame>? FrameAttached;

    /// <summary>The first frame with exactly this URL, or null.</summary>
    IFrame? FrameByUrl(string url);

    /// <summary>The first frame whose URL matches, or null.</summary>
    IFrame? FrameByUrl(Regex url);

    /// <summary>The first frame whose URL matches, or null.</summary>
    IFrame? FrameByUrl(Func<string, bool> predicate);

    /// <summary>Raised when an iframe is removed from the page.</summary>
    event EventHandler<IFrame>? FrameDetached;

    /// <summary>Enters an iframe: <c>page.FrameLocator("#payment").GetByLabel("Card")</c>.</summary>
    FrameLocator FrameLocator(string selector);

    /// <summary>Raised when a frame, the main one included, navigates to another document.</summary>
    event EventHandler<IFrame>? FrameNavigated;

    /// <inheritdoc/>
    ILocator GetByAltText(Regex text);

    /// <inheritdoc/>
    ILocator GetByAltText(string text, bool exact = false);

    /// <inheritdoc/>
    ILocator GetByLabel(Regex text);

    /// <inheritdoc/>
    ILocator GetByPlaceholder(Regex text);

    /// <inheritdoc/>
    ILocator GetByTestId(Regex testId);

    /// <inheritdoc/>
    ILocator GetByText(Regex text);

    /// <inheritdoc/>
    ILocator GetByTitle(Regex text);

    /// <summary>Goes back one history entry. The result is false when there is no previous entry.</summary>
    Task<HistoryNavigation> GoBackAsync(GotoOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Goes forward one history entry. The result is false when there is no next entry.</summary>
    Task<HistoryNavigation> GoForwardAsync(GotoOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Short for <c>Locator(selector).HoverAsync</c>.</summary>
    Task HoverAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Short for <c>Locator(selector).InnerTextAsync</c>.</summary>
    Task<string?> InnerTextAsync(string selector, CancellationToken cancellationToken = default);

    /// <summary>Short for <c>Locator(selector).IsVisibleAsync</c>.</summary>
    Task<bool> IsVisibleAsync(string selector, CancellationToken cancellationToken = default);

    /// <summary>The page origin's <c>localStorage</c>.</summary>
    WebStorage LocalStorage { get; }

    /// <summary>Prints the page to PDF. The page renders with print styles unless <see cref="EmulateMediaAsync"/> says otherwise.</summary>
    Task<byte[]> PdfAsync(PdfOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Raised when the page opens a window or tab, once it has committed its first document.</summary>
    event EventHandler<IPage>? Popup;

    /// <summary>Short for <c>Locator(selector).PressAsync</c>.</summary>
    Task PressAsync(string selector, string key, ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Removes the handlers added for a locator with the same description.</summary>
    Task RemoveLocatorHandlerAsync(ILocator locator);

    /// <summary>Raised when the page makes a request.</summary>
    event EventHandler<Request>? Request;

    /// <summary>Raised when a request fails: network errors, blocked or aborted requests.</summary>
    event EventHandler<Request>? RequestFailed;

    /// <summary>Raised when a request has received its whole response. An HTTP error status is not a failure.</summary>
    event EventHandler<Request>? RequestFinished;

    /// <summary>Raised when the headers of a response arrive.</summary>
    event EventHandler<Response>? Response;

    /// <summary>
    /// Intercepts requests of this page, its frames and workers. See
    /// <see cref="BrowserContext.RouteAsync(string, Func{Route, Task}, RouteOptions?, CancellationToken)"/>; the
    /// context's version also covers popups from their first request and service workers.
    /// </summary>
    Task RouteAsync(string urlGlob, Func<Route, Task> handler, RouteOptions? options = null, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="RouteAsync(string, Func{Route, Task}, RouteOptions?, CancellationToken)"/>
    Task RouteAsync(Regex url, Func<Route, Task> handler, RouteOptions? options = null, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="RouteAsync(string, Func{Route, Task}, RouteOptions?, CancellationToken)"/>
    Task RouteAsync(Func<string, bool> url, Func<Route, Task> handler, RouteOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Answers requests of this page from a recorded HTTP Archive.</summary>
    Task RouteFromHarAsync(string path, RouteFromHarOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="action"/> and returns the download it starts.</summary>
    Task<Download> RunAndWaitForDownloadAsync(Func<Task> action, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="action"/> and returns the file picker it opens.</summary>
    Task<FileChooser> RunAndWaitForFileChooserAsync(Func<Task> action, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="action"/> and returns the popup it opens.</summary>
    Task<IPage> RunAndWaitForPopupAsync(Func<Task> action, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="action"/> and returns the matching request it causes.</summary>
    Task<Request> RunAndWaitForRequestAsync(Func<Task> action, string urlGlob, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="action"/> and returns the matching request it causes.</summary>
    Task<Request> RunAndWaitForRequestAsync(Func<Task> action, Func<Request, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="action"/> and returns the matching response it causes.</summary>
    Task<Response> RunAndWaitForResponseAsync(Func<Task> action, string urlGlob, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="action"/> and returns the matching response it causes.</summary>
    Task<Response> RunAndWaitForResponseAsync(Func<Task> action, Func<Response, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="action"/> and returns the WebSocket it opens.</summary>
    Task<WebSocket> RunAndWaitForWebSocketAsync(Func<Task> action, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="action"/> and returns the worker it starts.</summary>
    Task<Worker> RunAndWaitForWorkerAsync(Func<Task> action, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Captures the viewport, the whole page or a part of it, as PNG or JPEG.</summary>
    Task<byte[]> ScreenshotAsync(ScreenshotOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Short for <c>Locator(selector).SelectOptionAsync</c>.</summary>
    Task<IReadOnlyList<string>> SelectOptionAsync(string selector, params string[] values);

    /// <summary>Short for <c>Locator(selector).SelectOptionAsync</c>.</summary>
    Task<IReadOnlyList<string>> SelectOptionAsync(string selector, string[] values, CancellationToken cancellationToken);

    /// <summary>The page origin's <c>sessionStorage</c>.</summary>
    WebStorage SessionStorage { get; }

    /// <summary>
    /// Headers sent with every request of this page, in addition to those of the context. A later call replaces them.
    /// </summary>
    Task SetExtraHttpHeadersAsync(IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="Locator.SetInputFilesAsync(string, double?, CancellationToken)"/>
    Task SetInputFilesAsync(string selector, string path, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="Locator.SetInputFilesAsync(string, double?, CancellationToken)"/>
    Task SetInputFilesAsync(string selector, IEnumerable<string> paths, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="Locator.SetInputFilesAsync(FilePayload, double?, CancellationToken)"/>
    Task SetInputFilesAsync(string selector, FilePayload file, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="Locator.SetInputFilesAsync(FilePayload, double?, CancellationToken)"/>
    Task SetInputFilesAsync(string selector, IEnumerable<FilePayload> files, CancellationToken cancellationToken = default);

    /// <summary>Resizes the viewport.</summary>
    Task SetViewportSizeAsync(ViewportSize size, CancellationToken cancellationToken = default);

    /// <summary>Touch gestures: tap, pinch and scroll. Enable touch emulation first with <see cref="Touchscreen.EnableAsync"/>.</summary>
    Touchscreen Touchscreen { get; }

    /// <summary>Short for <c>Locator(selector).TypeAsync</c>.</summary>
    Task TypeAsync(string selector, string text, TypeOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Short for <c>Locator(selector).UncheckAsync</c>.</summary>
    Task UncheckAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Removes every route of the page.</summary>
    Task UnrouteAllAsync();

    /// <summary>Removes the page's routes registered with this pattern, or only the one with this handler.</summary>
    Task UnrouteAsync(string urlGlob, Func<Route, Task>? handler = null);

    /// <summary>Removes the page's routes registered with this pattern, or only the one with this handler.</summary>
    Task UnrouteAsync(Regex url, Func<Route, Task>? handler = null);

    /// <summary>Removes the page's routes registered with this pattern, or only the one with this handler.</summary>
    Task UnrouteAsync(Func<string, bool> url, Func<Route, Task>? handler = null);

    /// <summary>The recording of this page; null unless <see cref="BrowserNewContextOptions.RecordVideoDir"/> is set.</summary>
    Video? Video { get; }

    /// <summary>Waits for the next download. Call it before the action that starts it.</summary>
    Task<Download> WaitForDownloadAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the next file picker. Call it before the action that opens the picker.</summary>
    Task<FileChooser> WaitForFileChooserAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Waits until a JavaScript expression evaluates to a truthy value. When the expression is a function, it is
    /// called, and a promise is awaited: <c>"() =&gt; window.ready"</c> waits for <c>window.ready</c>.
    /// </summary>
    Task WaitForFunctionAsync(string expression, WaitForFunctionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the next popup. Call it before the action that opens the popup.</summary>
    Task<IPage> WaitForPopupAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the next request whose URL matches the glob. Call it before the action that makes it.</summary>
    Task<Request> WaitForRequestAsync(string urlGlob, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the next matching request. Start it before what causes the request.</summary>
    Task<Request> WaitForRequestAsync(Regex url, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the next matching request. Start it before what causes the request.</summary>
    Task<Request> WaitForRequestAsync(Func<Request, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the next response whose URL matches the glob.</summary>
    Task<Response> WaitForResponseAsync(string urlGlob, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the next matching response. Start it before what causes the request.</summary>
    Task<Response> WaitForResponseAsync(Regex url, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the next matching response. Start it before what causes the request.</summary>
    Task<Response> WaitForResponseAsync(Func<Response, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Short for <c>Locator(selector).WaitForAsync</c>.</summary>
    Task WaitForSelectorAsync(string selector, WaitForOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits until the URL matches <paramref name="url"/>.</summary>
    Task WaitForUrlAsync(Regex url, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits until a predicate returns true for the current URL.</summary>
    Task WaitForUrlAsync(Func<string, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the page to open a WebSocket.</summary>
    Task<WebSocket> WaitForWebSocketAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the next worker. Call it before the action that starts the worker.</summary>
    Task<Worker> WaitForWorkerAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Raised when the page or one of its workers opens a WebSocket.</summary>
    event EventHandler<WebSocket>? WebSocket;

    /// <summary>Raised when the page starts a dedicated web worker. Handlers run before the worker's script.</summary>
    event EventHandler<Worker>? Worker;

    /// <summary>The dedicated workers of the page that are running.</summary>
    IReadOnlyList<Worker> Workers { get; }

    /// <inheritdoc cref="Page.PickLocatorAsync"/>
    Task<PickedLocator?> PickLocatorAsync(double timeout = 0, CancellationToken cancellationToken = default);

    // Waits and shortcuts added with the Playwright-compatible surface.
    Task WaitForTimeoutAsync(double timeout, CancellationToken cancellationToken = default);
    Task PauseAsync(CancellationToken cancellationToken = default);
    Task BringToFrontAsync(CancellationToken cancellationToken = default);
    Task WaitForNavigationAsync(WaitUntilState waitUntil = WaitUntilState.Load, double? timeout = null, CancellationToken cancellationToken = default);
    Task RunAndWaitForNavigationAsync(Func<Task> action, WaitUntilState waitUntil = WaitUntilState.Load, double? timeout = null, CancellationToken cancellationToken = default);
    Task DblClickAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default);
    Task TapAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default);
    Task FocusAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default);
    Task SetCheckedAsync(string selector, bool checkedState, ActionOptions? options = null, CancellationToken cancellationToken = default);
    Task<string?> GetAttributeAsync(string selector, string name, double? timeout = null, CancellationToken cancellationToken = default);
    Task<string?> InnerHTMLAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default);
    Task<string?> InputValueAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default);
    Task<bool> IsCheckedAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default);
    Task<bool> IsEnabledAsync(string selector, CancellationToken cancellationToken = default);
    Task<bool> IsDisabledAsync(string selector, CancellationToken cancellationToken = default);
    Task<bool> IsEditableAsync(string selector, CancellationToken cancellationToken = default);
    Task<bool> IsHiddenAsync(string selector, CancellationToken cancellationToken = default);
    Task<ConsoleMessage> WaitForConsoleMessageAsync(Func<ConsoleMessage, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default);
    Task<ConsoleMessage> RunAndWaitForConsoleMessageAsync(Func<Task> action, Func<ConsoleMessage, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default);
    Task<Request> WaitForRequestFinishedAsync(Func<Request, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default);
    Task<Request> RunAndWaitForRequestFinishedAsync(Func<Task> action, Func<Request, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default);
    Task<ElementHandle?> QuerySelectorAsync(string selector, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ElementHandle>> QuerySelectorAllAsync(string selector, CancellationToken cancellationToken = default);
    Task<Page?> OpenerAsync();
    Task<string> AriaSnapshotAsync(CancellationToken cancellationToken = default);
    Task RequestGCAsync(CancellationToken cancellationToken = default);
    Task HideHighlightAsync(CancellationToken cancellationToken = default);
    void SetDefaultNavigationTimeout(double milliseconds);
    Task<IReadOnlyList<ConsoleMessage>> ConsoleMessagesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> PageErrorsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Request>> RequestsAsync(CancellationToken cancellationToken = default);

    /// <summary>Frames and annotations of this page. See <see cref="IScreencast"/>.</summary>
    IScreencast Screencast { get; }

    /// <summary>The WebMCP tools of the main frame.</summary>
    IWebMCP Webmcp { get; }

    /// <summary>The ARIA snapshot of the page as JSON.</summary>
    Task<string> AriaSnapshotJSONAsync(PageAriaSnapshotJSONOptions? options = null, CancellationToken cancellationToken = default);
}
