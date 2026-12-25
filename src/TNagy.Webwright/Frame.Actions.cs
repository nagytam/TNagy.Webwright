using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

// Selector shortcuts of the frame, as Playwright's frame.<action>(selector). Each one is the locator's method.
public sealed partial class Frame
{
    /// <summary>Waits the given number of milliseconds. See <see cref="Page.WaitForTimeoutAsync"/>.</summary>
    public Task WaitForTimeoutAsync(double timeout, CancellationToken cancellationToken = default) =>
        Task.Delay(TimeSpan.FromMilliseconds(timeout), cancellationToken);

    /// <summary>Drags the element matched by <paramref name="source"/> onto the one matched by <paramref name="target"/>.</summary>
    public Task DragAndDropAsync(string source, string target, DragOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(source).DragToAsync(Locator(target), options, cancellationToken);

    /// <summary>Waits for an element matching the selector to reach the state in <paramref name="options"/>.</summary>
    public Task WaitForSelectorAsync(string selector, WaitForOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(selector).WaitForAsync(options, cancellationToken);

    /// <summary>The first element matching the selector, or null. Does not wait.</summary>
    public Task<ElementHandle?> QuerySelectorAsync(string selector, CancellationToken cancellationToken = default) =>
        Locator(selector).FirstElementOrNullAsync(cancellationToken);

    /// <summary>The elements matching the selector right now. Does not wait.</summary>
    public Task<IReadOnlyList<ElementHandle>> QuerySelectorAllAsync(string selector, CancellationToken cancellationToken = default) =>
        Locator(selector).ElementHandlesAsync(cancellationToken);

    /// <summary>Runs an expression with the first matching element; see <see cref="Page.EvalOnSelectorAsync{T}"/>.</summary>
    public async Task<T?> EvalOnSelectorAsync<T>(string selector, string expression, object? arg = null, CancellationToken cancellationToken = default)
    {
        var element = await QuerySelectorAsync(selector, cancellationToken).ConfigureAwait(false)
            ?? throw new WebwrightException($"No element matches \"{selector}\".");
        await using (element)
        {
            return await element.EvaluateAsync<T>(expression, arg, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Runs an expression with the array of matching elements; see <see cref="Page.EvalOnSelectorAllAsync{T}"/>.</summary>
    public async Task<T?> EvalOnSelectorAllAsync<T>(string selector, string expression, object? arg = null, CancellationToken cancellationToken = default)
    {
        await using var elements = await Locator(selector).ElementArrayAsync(cancellationToken).ConfigureAwait(false);
        return await elements.EvaluateAsync<T>(expression, arg, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Short for <c>Locator(selector).ClickAsync</c>.</summary>
    public Task ClickAsync(string selector, ClickOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(selector).ClickAsync(options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).DblClickAsync</c>.</summary>
    public Task DblClickAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(selector).DblClickAsync(options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).FillAsync</c>.</summary>
    public Task FillAsync(string selector, string value, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(selector).FillAsync(value, options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).TypeAsync</c>.</summary>
    public Task TypeAsync(string selector, string text, TypeOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(selector).TypeAsync(text, options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).PressAsync</c>.</summary>
    public Task PressAsync(string selector, string key, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(selector).PressAsync(key, options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).HoverAsync</c>.</summary>
    public Task HoverAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(selector).HoverAsync(options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).CheckAsync</c>.</summary>
    public Task CheckAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(selector).CheckAsync(options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).UncheckAsync</c>.</summary>
    public Task UncheckAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(selector).UncheckAsync(options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).SetCheckedAsync</c>.</summary>
    public Task SetCheckedAsync(string selector, bool checkedState, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(selector).SetCheckedAsync(checkedState, options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).TapAsync</c>.</summary>
    public Task TapAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(selector).TapAsync(options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).FocusAsync</c>.</summary>
    public Task FocusAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default) =>
        Locator(selector).FocusAsync(timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).DispatchEventAsync</c>.</summary>
    public Task DispatchEventAsync(string selector, string type, object? eventInit = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        Locator(selector).DispatchEventAsync(type, eventInit, timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).SelectOptionAsync</c>.</summary>
    public Task SelectOptionAsync(string selector, string value, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Locator(selector).SelectOptionAsync(value, options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).SetInputFilesAsync</c>.</summary>
    public Task SetInputFilesAsync(string selector, string path, double? timeout = null, CancellationToken cancellationToken = default) =>
        Locator(selector).SetInputFilesAsync(path, timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).SetInputFilesAsync</c>.</summary>
    public Task SetInputFilesAsync(string selector, IEnumerable<string> paths, double? timeout = null, CancellationToken cancellationToken = default) =>
        Locator(selector).SetInputFilesAsync(paths, timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).GetAttributeAsync</c>.</summary>
    public Task<string?> GetAttributeAsync(string selector, string name, double? timeout = null, CancellationToken cancellationToken = default) =>
        Locator(selector).GetAttributeAsync(name, timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).InnerHTMLAsync</c>.</summary>
    public Task<string?> InnerHTMLAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default) =>
        Locator(selector).InnerHTMLAsync(timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).InnerTextAsync</c>.</summary>
    public Task<string?> InnerTextAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default) =>
        Locator(selector).InnerTextAsync(timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).TextContentAsync</c>.</summary>
    public Task<string?> TextContentAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default) =>
        Locator(selector).TextContentAsync(timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).InputValueAsync</c>.</summary>
    public Task<string?> InputValueAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default) =>
        Locator(selector).InputValueAsync(timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).IsCheckedAsync</c>.</summary>
    public Task<bool> IsCheckedAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default) =>
        Locator(selector).IsCheckedAsync(timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).IsDisabledAsync</c>.</summary>
    public Task<bool> IsDisabledAsync(string selector, CancellationToken cancellationToken = default) =>
        Locator(selector).IsDisabledAsync(cancellationToken);

    /// <summary>Short for <c>Locator(selector).IsEditableAsync</c>.</summary>
    public Task<bool> IsEditableAsync(string selector, CancellationToken cancellationToken = default) =>
        Locator(selector).IsEditableAsync(cancellationToken);

    /// <summary>Short for <c>Locator(selector).IsEnabledAsync</c>.</summary>
    public Task<bool> IsEnabledAsync(string selector, CancellationToken cancellationToken = default) =>
        Locator(selector).IsEnabledAsync(cancellationToken);

    /// <summary>Short for <c>Locator(selector).IsHiddenAsync</c>.</summary>
    public Task<bool> IsHiddenAsync(string selector, CancellationToken cancellationToken = default) =>
        Locator(selector).IsHiddenAsync(cancellationToken);

    /// <summary>Short for <c>Locator(selector).IsVisibleAsync</c>.</summary>
    public Task<bool> IsVisibleAsync(string selector, CancellationToken cancellationToken = default) =>
        Locator(selector).IsVisibleAsync(cancellationToken);
}
