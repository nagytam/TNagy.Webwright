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
    event EventHandler<PageError>? PageError;
}
