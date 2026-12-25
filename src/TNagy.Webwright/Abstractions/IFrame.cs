namespace TNagy.Webwright;

/// <summary>A frame of a page. Elements are found with the same methods as on <see cref="IPage"/>.</summary>
public interface IFrame
{
    /// <summary>The page this frame belongs to.</summary>
    IPage Page { get; }

    /// <summary>The frame's name, or an empty string.</summary>
    string Name { get; }

    /// <summary>The frame's current URL.</summary>
    string Url { get; }

    /// <summary>The frame this one is nested in, or <c>null</c> for the main frame.</summary>
    IFrame? ParentFrame { get; }

    /// <summary>Whether the frame has been detached from the page.</summary>
    bool IsDetached { get; }

    /// <summary>Whether this is the main frame of the page.</summary>
    bool IsMainFrame { get; }

    /// <summary>Elements matching a selector inside this frame.</summary>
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

    /// <summary>Evaluates a JavaScript expression in this frame and returns its value.</summary>
    Task<T?> EvaluateAsync<T>(string expression, CancellationToken cancellationToken = default);

    /// <summary>Evaluates a JavaScript function with an argument in this frame and returns its value.</summary>
    Task<T?> EvaluateAsync<T>(string expression, object? arg, CancellationToken cancellationToken = default);

    /// <summary>The document title of this frame.</summary>
    Task<string> TitleAsync(CancellationToken cancellationToken = default);

    /// <summary>The HTML of this frame.</summary>
    Task<string> ContentAsync(CancellationToken cancellationToken = default);

    /// <summary>Waits until this frame reaches the load state.</summary>
    Task WaitForLoadStateAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Elements by their ARIA role.</summary>
    ILocator GetByRole(AriaRole role, GetByRoleOptions? options = null);

    /// <summary>Elements by their label, with options.</summary>
    ILocator GetByLabel(string text, GetByLabelOptions options);

    /// <summary>Evaluates a JavaScript expression in this frame and returns its JSON value.</summary>
    Task<System.Text.Json.JsonElement?> EvaluateAsync(string expression, CancellationToken cancellationToken = default);

    /// <summary>Evaluates a JavaScript function with an argument in this frame and returns its JSON value.</summary>
    Task<System.Text.Json.JsonElement?> EvaluateAsync(string expression, object? arg, CancellationToken cancellationToken = default);
}
