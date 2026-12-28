using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

// Waits, navigation waits and shortcuts for the selector-based actions and queries that Playwright offers on the page.
public sealed partial class Page
{
    /// <summary>
    /// Waits the given number of milliseconds. Prefer waiting for a condition (<see cref="WaitForSelectorAsync(string, WaitForOptions?, CancellationToken)"/>,
    /// <see cref="WaitForFunctionAsync(string, WaitForFunctionOptions?, CancellationToken)"/>); a fixed delay is for timing-sensitive checks.
    /// </summary>
    public Task WaitForTimeoutAsync(double timeout, CancellationToken cancellationToken = default) =>
        Task.Delay(TimeSpan.FromMilliseconds(timeout), cancellationToken);

    /// <summary>
    /// Pauses so that a headed run can be inspected: waits until Enter is pressed in the console. Returns at once when the
    /// console input is redirected, for example in a CI job.
    /// </summary>
    public async Task PauseAsync(CancellationToken cancellationToken = default)
    {
        if (System.Console.IsInputRedirected)
        {
            return;
        }

        System.Console.WriteLine("Paused. Press Enter to continue.");
        await Task.Run(() => System.Console.ReadLine(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Brings the page's tab to the front of its window.</summary>
    public async Task BringToFrontAsync(CancellationToken cancellationToken = default) =>
        await Session.SendAsync("Page.bringToFront", null, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Waits for the main frame to navigate and then for the <paramref name="waitUntil"/> load state. Navigations in
    /// frames are not counted. Unlike Playwright, this does not return the response.
    /// </summary>
    public Task WaitForNavigationAsync(WaitUntilState waitUntil = WaitUntilState.Load, double? timeout = null, CancellationToken cancellationToken = default) =>
        NavigationWaiter(null, waitUntil, timeout, cancellationToken, target: null);

    /// <summary>Runs <paramref name="action"/> and waits for the main frame to navigate because of it, see <see cref="WaitForNavigationAsync"/>.</summary>
    public Task RunAndWaitForNavigationAsync(Func<Task> action, WaitUntilState waitUntil = WaitUntilState.Load, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return NavigationWaiter(action, waitUntil, timeout, cancellationToken, target: null);
    }

    /// <summary>Waits for <paramref name="target"/> (or the main frame when null) to navigate, then for its document to load.</summary>
    internal async Task NavigationWaiter(Func<Task>? action, WaitUntilState waitUntil, double? timeout, CancellationToken cancellationToken, Frame? target)
    {
        var (subscribe, unsubscribe) = EventWaiter.Adapt<Frame>(h => FrameNavigated += h, h => FrameNavigated -= h);
        await BrowserContext.Matching(
            subscribe,
            unsubscribe,
            frame => target is null ? frame.IsMainFrame : ReferenceEquals(frame, target),
            action,
            timeout ?? DefaultTimeout,
            "waiting for navigation",
            cancellationToken).ConfigureAwait(false);
        if (target is null)
        {
            await WaitForLoadStateAsync(waitUntil, timeout, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // Lifecycle events are tracked per loader, so the state is waited for on the frame's new document.
            // Waiting for the state asked for, as Playwright does, avoids a readyState poll after the event.
            await Waiter.WithTimeoutAsync(timeout ?? DefaultTimeout, "waiting for navigation", ct =>
                WaitForLifecycleAfterNavigationAsync(target.LoaderId, waitUntil, ct), cancellationToken).ConfigureAwait(false);
        }
    }

    // Shortcuts that delegate to a locator built from the selector, mirroring Playwright's page.<action>(selector) family.

    /// <summary>Short for <c>Locator(selector).DblClickAsync</c>.</summary>
    public Task DblClickAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Target(selector).DblClickAsync(options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).TapAsync</c>.</summary>
    public Task TapAsync(string selector, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Target(selector).TapAsync(options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).FocusAsync</c>.</summary>
    public Task FocusAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default) =>
        Target(selector).FocusAsync(timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).SetCheckedAsync</c>.</summary>
    public Task SetCheckedAsync(string selector, bool checkedState, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        Target(selector).SetCheckedAsync(checkedState, options, cancellationToken);

    /// <summary>Short for <c>Locator(selector).GetAttributeAsync</c>.</summary>
    public Task<string?> GetAttributeAsync(string selector, string name, double? timeout = null, CancellationToken cancellationToken = default) =>
        Target(selector).GetAttributeAsync(name, timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).InnerHTMLAsync</c>.</summary>
    public Task<string?> InnerHTMLAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default) =>
        Target(selector).InnerHTMLAsync(timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).InputValueAsync</c>.</summary>
    public Task<string?> InputValueAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default) =>
        Target(selector).InputValueAsync(timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).IsCheckedAsync</c>.</summary>
    public Task<bool> IsCheckedAsync(string selector, double? timeout = null, CancellationToken cancellationToken = default) =>
        Target(selector).IsCheckedAsync(timeout, cancellationToken);

    /// <summary>Short for <c>Locator(selector).IsEnabledAsync</c>.</summary>
    public Task<bool> IsEnabledAsync(string selector, CancellationToken cancellationToken = default) =>
        Target(selector).IsEnabledAsync(cancellationToken);

    /// <summary>Short for <c>Locator(selector).IsDisabledAsync</c>.</summary>
    public Task<bool> IsDisabledAsync(string selector, CancellationToken cancellationToken = default) =>
        Target(selector).IsDisabledAsync(cancellationToken);

    /// <summary>Short for <c>Locator(selector).IsEditableAsync</c>.</summary>
    public Task<bool> IsEditableAsync(string selector, CancellationToken cancellationToken = default) =>
        Target(selector).IsEditableAsync(cancellationToken);

    /// <summary>Short for <c>Locator(selector).IsHiddenAsync</c>.</summary>
    public Task<bool> IsHiddenAsync(string selector, CancellationToken cancellationToken = default) =>
        Target(selector).IsHiddenAsync(cancellationToken);
}
