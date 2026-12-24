using System.Text.Json;
using Sharpwright.Internal;
using Sharpwright.Internal.Cdp;

namespace Sharpwright;

/// <summary>
/// A lazy reference to one or more elements. Locators re-query the DOM every time they are used, and actions
/// auto-wait until the element is attached, visible, enabled and receiving pointer events.
/// Actions are strict: they fail if the locator matches more than one element. Use <see cref="First"/>, <see cref="Nth"/> or <see cref="Filter"/> to narrow it.
/// </summary>
public sealed class Locator
{
    private readonly IReadOnlyList<LocatorStep> _steps;
    private readonly string _specJson;

    internal Locator(Page page, IReadOnlyList<LocatorStep> steps)
    {
        Page = page;
        _steps = steps;
        _specJson = System.Text.Json.JsonSerializer.Serialize(steps, Json.Options);
    }

    public Page Page { get; }

    // ----- Chaining -----

    /// <summary>Finds elements inside the elements of this locator.</summary>
    public Locator Locate(string selector) => Chain(LocatorStep.ParseSelector(selector));

    public Locator GetByText(string text, bool exact = false) => Chain(new LocatorStep("text", text, Exact: exact));

    public Locator GetByRole(string role, GetByRoleOptions? options = null) =>
        Chain(new LocatorStep("role", Role: role, Name: options?.Name, Exact: options?.Exact ?? false));

    public Locator GetByLabel(string text, bool exact = false) => Chain(new LocatorStep("label", text, Exact: exact));

    public Locator GetByPlaceholder(string text, bool exact = false) => Chain(new LocatorStep("placeholder", text, Exact: exact));

    public Locator GetByTestId(string testId) => Chain(new LocatorStep("testid", testId, Exact: true));

    public Locator GetByTitle(string text, bool exact = false) => Chain(new LocatorStep("title", text, Exact: exact));

    /// <summary>Matches the first element of the current set.</summary>
    public Locator First() => Nth(0);

    /// <summary>Matches the last element of the current set.</summary>
    public Locator Last() => Nth(-1);

    /// <summary>Matches the element at <paramref name="index"/> (zero-based; negative counts from the end).</summary>
    public Locator Nth(int index) => Chain(new LocatorStep("nth", Index: index));

    /// <summary>Keeps only the elements that contain the given text.</summary>
    public Locator Filter(FilterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.HasText is null ? this : Chain(new LocatorStep("filter", HasText: options.HasText));
    }

    private Locator Chain(params LocatorStep[] more) => new(Page, _steps.Concat(more).ToArray());

    public override string ToString() => "Locator(" + string.Join(" >> ", _steps.Select(s => s.Describe())) + ")";

    // ----- Querying -----

    /// <summary>Number of matching elements right now. Does not wait.</summary>
    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        var (count, _) = await ResolveAsync(cancellationToken).ConfigureAwait(false);
        return count;
    }

    public Task<IReadOnlyList<string>> AllTextContentsAsync(CancellationToken cancellationToken = default) =>
        ValuesAsync("textContent", cancellationToken);

    public Task<IReadOnlyList<string>> AllInnerTextsAsync(CancellationToken cancellationToken = default) =>
        ValuesAsync("innerText", cancellationToken);

    // ----- Reads (auto-wait for attachment) -----

    public Task<string?> TextContentAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get text content", timeout, (el, ct) => el.CallValueAsync<string>("function(){ return this.textContent; }", ct), cancellationToken);

    public Task<string?> InnerTextAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get inner text", timeout, (el, ct) => el.CallValueAsync<string>("function(){ return this.innerText; }", ct), cancellationToken);

    public Task<string?> InnerHTMLAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get inner HTML", timeout, (el, ct) => el.CallValueAsync<string>("function(){ return this.innerHTML; }", ct), cancellationToken);

    public Task<string?> InputValueAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get input value", timeout, (el, ct) => el.CallValueAsync<string>(
            "function(){ if (!('value' in this)) throw new Error('Element does not have a value'); return this.value; }", ct), cancellationToken);

    public Task<string?> GetAttributeAsync(string name, double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get attribute " + name, timeout, (el, ct) => el.CallValueAsync<string>(
            "function(n){ return this.getAttribute(n); }", ct, name), cancellationToken);

    public Task<BoundingBox?> BoundingBoxAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("get bounding box", timeout, VisibleReadiness, async (el, ct) =>
        {
            var rect = await el.CallAsync("function(){ const r = this.getBoundingClientRect(); return { x: r.x, y: r.y, width: r.width, height: r.height }; }", ct).ConfigureAwait(false);
            var value = rect.GetProperty("value");
            return Attempt<BoundingBox?>.Done(new BoundingBox(
                value.GetProperty("x").GetDouble(),
                value.GetProperty("y").GetDouble(),
                value.GetProperty("width").GetDouble(),
                value.GetProperty("height").GetDouble()));
        }, cancellationToken);

    /// <summary>Runs a JavaScript function with the element as its argument, e.g. <c>"el =&gt; el.dataset.id"</c>.</summary>
    public Task<T?> EvaluateAsync<T>(string functionDeclaration, double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("evaluate", timeout, null, async (el, ct) =>
        {
            var result = await Page.CallFunctionAsync(el.ObjectId, functionDeclaration, new object?[] { new Page.RemoteRef(el.ObjectId) }, true, ct).ConfigureAwait(false);
            return Attempt<T?>.Done(Json.ValueOf<T>(result));
        }, cancellationToken);

    /// <summary>True when the element exists and is visible. Does not wait.</summary>
    public async Task<bool> IsVisibleAsync(CancellationToken cancellationToken = default) =>
        (await InspectOrNullAsync(cancellationToken).ConfigureAwait(false))?.Visible ?? false;

    public async Task<bool> IsHiddenAsync(CancellationToken cancellationToken = default) => !await IsVisibleAsync(cancellationToken).ConfigureAwait(false);

    public async Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default) =>
        (await InspectOrNullAsync(cancellationToken).ConfigureAwait(false))?.Enabled ?? false;

    public async Task<bool> IsDisabledAsync(CancellationToken cancellationToken = default) => !await IsEnabledAsync(cancellationToken).ConfigureAwait(false);

    public async Task<bool> IsEditableAsync(CancellationToken cancellationToken = default) =>
        (await InspectOrNullAsync(cancellationToken).ConfigureAwait(false))?.Editable ?? false;

    public Task<bool> IsCheckedAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("check state", timeout, null, async (el, ct) => Attempt<bool>.Done((await el.InspectAsync(ct).ConfigureAwait(false)).Checked), cancellationToken);

    // ----- Actions (auto-wait for actionability) -----

    public async Task ClickAsync(ClickOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ClickOptions();
        await PerformAsync("click", options.Timeout, options.Force ? null : ActionableReadiness, async (el, ct) =>
        {
            var point = await el.PointAsync(ct).ConfigureAwait(false);
            if (!options.Force && !point.Hit)
            {
                return Attempt<bool>.Pending("element is outside the viewport or obscured by another element");
            }

            await Page.Mouse.ClickAsync(point.X, point.Y, options, ct).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task DblClickAsync(ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        ClickAsync(new ClickOptions { Timeout = options?.Timeout, Force = options?.Force ?? false, ClickCount = 2 }, cancellationToken);

    public async Task HoverAsync(ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ActionOptions();
        await PerformAsync("hover", options.Timeout, options.Force ? null : VisibleReadiness, async (el, ct) =>
        {
            var point = await el.PointAsync(ct).ConfigureAwait(false);
            if (!options.Force && !point.Hit)
            {
                return Attempt<bool>.Pending("element is obscured by another element");
            }

            await Page.Mouse.MoveAsync(point.X, point.Y, ct).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Taps the element with touch input. Requires touch emulation (<see cref="Touchscreen.EnableAsync"/>).</summary>
    public async Task TapAsync(ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ActionOptions();
        await PerformAsync("tap", options.Timeout, options.Force ? null : ActionableReadiness, async (el, ct) =>
        {
            var point = await el.PointAsync(ct).ConfigureAwait(false);
            if (!options.Force && !point.Hit)
            {
                return Attempt<bool>.Pending("element is outside the viewport or obscured by another element");
            }

            await Page.Touchscreen.TapAsync(point.X, point.Y, ct).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The accessible role the browser computes for the element (e.g. "button"), exact rather than approximated.</summary>
    public Task<string?> AccessibleRoleAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get accessible role", timeout,
            async (el, ct) => (await AccessibilityInspector.DescribeElementAsync(Page, el.ObjectId, ct).ConfigureAwait(false)).Role, cancellationToken);

    /// <summary>The accessible name the browser computes for the element.</summary>
    public Task<string?> AccessibleNameAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get accessible name", timeout,
            async (el, ct) => (await AccessibilityInspector.DescribeElementAsync(Page, el.ObjectId, ct).ConfigureAwait(false)).Name, cancellationToken);

    /// <summary>Replaces the value of an input, textarea or contenteditable element and fires input/change events.</summary>
    public async Task FillAsync(string value, ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ActionOptions();
        await PerformAsync("fill", options.Timeout, options.Force ? null : EditableReadiness, async (el, ct) =>
        {
            await el.CallAsync("function(v){ window.__sharpwright.fill(this, v); return true; }", ct, value).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task ClearAsync(ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        FillAsync(string.Empty, options, cancellationToken);

    /// <summary>Focuses the element and types the text key by key.</summary>
    public async Task TypeAsync(string text, TypeOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new TypeOptions();
        await PerformAsync("type into", options.Timeout, options.Force ? null : EditableReadiness, async (el, ct) =>
        {
            await el.CallAsync("function(){ this.focus(); return true; }", ct).ConfigureAwait(false);
            await Page.Keyboard.TypeAsync(text, options.Delay, ct).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Focuses the element and presses a key or chord, e.g. "Enter" or "Control+A".</summary>
    public async Task PressAsync(string key, ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ActionOptions();
        await PerformAsync("press " + key, options.Timeout, options.Force ? null : ActionableReadiness, async (el, ct) =>
        {
            await el.CallAsync("function(){ this.focus(); return true; }", ct).ConfigureAwait(false);
            await Page.Keyboard.PressAsync(key, ct).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task FocusAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("focus", timeout, null, async (el, ct) =>
        {
            await el.CallAsync("function(){ this.focus(); return true; }", ct).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken);

    public Task CheckAsync(ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        SetCheckedAsync(true, options, cancellationToken);

    public Task UncheckAsync(ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        SetCheckedAsync(false, options, cancellationToken);

    /// <summary>Clicks the element if needed so that its checked state equals <paramref name="checkedState"/>.</summary>
    public async Task SetCheckedAsync(bool checkedState, ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ActionOptions();
        await PerformAsync("set checked", options.Timeout, options.Force ? null : ActionableReadiness, async (el, ct) =>
        {
            var state = await el.InspectAsync(ct).ConfigureAwait(false);
            if (state.Checked == checkedState)
            {
                return Attempt<bool>.Done(true);
            }

            var point = await el.PointAsync(ct).ConfigureAwait(false);
            if (!options.Force && !point.Hit)
            {
                return Attempt<bool>.Pending("element is obscured by another element");
            }

            await Page.Mouse.ClickAsync(point.X, point.Y, null, ct).ConfigureAwait(false);
            var after = await el.InspectAsync(ct).ConfigureAwait(false);
            if (after.Checked != checkedState)
            {
                throw new SharpwrightException("Clicking the element did not change its checked state.");
            }

            return Attempt<bool>.Done(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Selects options of a select element by value or label. Returns the selected values.</summary>
    public Task<IReadOnlyList<string>> SelectOptionAsync(string[] values, ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ActionOptions();
        return PerformAsync("select option", options.Timeout, options.Force ? null : EnabledReadiness, async (el, ct) =>
        {
            var result = await el.CallAsync("function(v){ return window.__sharpwright.selectOptions(this, v); }", ct, (object?)values).ConfigureAwait(false);
            var selected = result.GetProperty("value").Deserialize<List<string>>(Json.Options) ?? new List<string>();
            return Attempt<IReadOnlyList<string>>.Done(selected);
        }, cancellationToken);
    }

    public Task ScrollIntoViewIfNeededAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("scroll into view", timeout, null, async (el, ct) =>
        {
            await el.PointAsync(ct).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken);

    /// <summary>Captures a PNG of this element.</summary>
    public async Task<byte[]> ScreenshotAsync(ScreenshotOptions? options = null, CancellationToken cancellationToken = default)
    {
        var bytes = await PerformAsync("take screenshot", null, VisibleReadiness, async (el, ct) =>
        {
            await el.PointAsync(ct).ConfigureAwait(false);
            var rect = (await el.CallAsync(
                "function(){ const r = this.getBoundingClientRect(); return { x: r.left + window.scrollX, y: r.top + window.scrollY, width: r.width, height: r.height }; }",
                ct).ConfigureAwait(false)).GetProperty("value");
            var clip = new BoundingBox(rect.GetProperty("x").GetDouble(), rect.GetProperty("y").GetDouble(), rect.GetProperty("width").GetDouble(), rect.GetProperty("height").GetDouble());
            return Attempt<byte[]>.Done(await Page.CaptureScreenshotAsync(clip, fullPage: false, ct).ConfigureAwait(false));
        }, cancellationToken).ConfigureAwait(false);

        if (options?.Path is { } path)
        {
            await File.WriteAllBytesAsync(path, bytes, cancellationToken).ConfigureAwait(false);
        }

        return bytes;
    }

    /// <summary>Waits for the element to reach <see cref="WaitForOptions.State"/>.</summary>
    public Task WaitForAsync(WaitForOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new WaitForOptions();
        var state = options.State;
        return Waiter.PollAsync(
            ct => SafeAsync(async token =>
            {
                var (count, objectId) = await ResolveAsync(token).ConfigureAwait(false);
                EnsureSingle(count);
                if (state == WaitForState.Detached)
                {
                    return count == 0 ? Attempt<bool>.Done(true) : Attempt<bool>.Pending("element is still attached");
                }

                if (state == WaitForState.Attached)
                {
                    return count == 1 ? Attempt<bool>.Done(true) : Attempt<bool>.Pending("element not found");
                }

                if (count == 0)
                {
                    return state == WaitForState.Hidden ? Attempt<bool>.Done(true) : Attempt<bool>.Pending("element not found");
                }

                var visible = (await new ElementHandle(Page, objectId!).InspectAsync(token).ConfigureAwait(false)).Visible;
                var satisfied = state == WaitForState.Visible ? visible : !visible;
                return satisfied ? Attempt<bool>.Done(true) : Attempt<bool>.Pending(visible ? "element is visible" : "element is not visible");
            }, ct),
            options.Timeout ?? Page.DefaultTimeout,
            $"waiting for {this} to be {state.ToString().ToLowerInvariant()}",
            cancellationToken);
    }

    // ----- Internals shared with assertions -----

    /// <summary>Returns the element state, or null when no element matches. Throws in strict mode when several match.</summary>
    internal async Task<ElementState?> InspectOrNullAsync(CancellationToken cancellationToken)
    {
        var (count, objectId) = await ResolveAsync(cancellationToken).ConfigureAwait(false);
        EnsureSingle(count);
        return count == 0 ? null : await new ElementHandle(Page, objectId!).InspectAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a value from the single matching element. Found is false when nothing matches.</summary>
    internal async Task<(bool Found, T? Value)> ReadAsync<T>(Func<ElementHandle, CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        var (count, objectId) = await ResolveAsync(cancellationToken).ConfigureAwait(false);
        EnsureSingle(count);
        if (count == 0)
        {
            return (false, default);
        }

        return (true, await read(new ElementHandle(Page, objectId!), cancellationToken).ConfigureAwait(false));
    }

    internal async Task<IReadOnlyList<string>> ValuesAsync(string property, CancellationToken cancellationToken)
    {
        var values = await Page.EvaluateAsync<List<string>>($"window.__sharpwright.values({_specJson}, {JsonSerializer.Serialize(property)})", cancellationToken).ConfigureAwait(false);
        return values ?? new List<string>();
    }

    internal async Task<(int Count, string? ObjectId)> ResolveAsync(CancellationToken cancellationToken)
    {
        var count = await Page.EvaluateAsync<int>($"window.__sharpwright.query({_specJson})", cancellationToken).ConfigureAwait(false);
        if (count != 1)
        {
            return (count, null);
        }

        var remote = await Page.EvaluateRemoteAsync("window.__sharpwright.last[0]", returnByValue: false, cancellationToken).ConfigureAwait(false);
        return (1, remote.GetProperty("objectId").GetString());
    }

    private void EnsureSingle(int count)
    {
        if (count > 1)
        {
            throw new StrictModeViolationException(
                $"strict mode violation: {this} resolved to {count} elements. Use First(), Nth() or Filter() to pick one.");
        }
    }

    private Task<T?> ReadValueAsync<T>(string action, double? timeout, Func<ElementHandle, CancellationToken, Task<T?>> read, CancellationToken cancellationToken) =>
        PerformAsync<T?>(action, timeout, null, async (el, token) => Attempt<T?>.Done(await read(el, token).ConfigureAwait(false)), cancellationToken);

    private Task<T> PerformAsync<T>(
        string action,
        double? timeout,
        Func<ElementState, string?>? readiness,
        Func<ElementHandle, CancellationToken, Task<Attempt<T>>> perform,
        CancellationToken cancellationToken)
    {
        return Waiter.PollAsync(ct => SafeAsync(async token =>
        {
            var (count, objectId) = await ResolveAsync(token).ConfigureAwait(false);
            if (count == 0)
            {
                return Attempt<T>.Pending("element(s) not found");
            }

            EnsureSingle(count);
            var handle = new ElementHandle(Page, objectId!);
            if (readiness is not null)
            {
                var state = await handle.InspectAsync(token).ConfigureAwait(false);
                var reason = readiness(state);
                if (reason is not null)
                {
                    return Attempt<T>.Pending(reason);
                }
            }

            return await perform(handle, token).ConfigureAwait(false);
        }, ct), timeout ?? Page.DefaultTimeout, $"{action} {this}", cancellationToken);
    }

    /// <summary>Protocol errors such as a detached element are retried; everything else propagates.</summary>
    private static async Task<Attempt<T>> SafeAsync<T>(Func<CancellationToken, Task<Attempt<T>>> body, CancellationToken cancellationToken)
    {
        try
        {
            return await body(cancellationToken).ConfigureAwait(false);
        }
        catch (CdpException ex)
        {
            return Attempt<T>.Pending("element is not available: " + ex.Message);
        }
    }

    private static string? VisibleReadiness(ElementState s) => s.Visible ? null : "element is not visible";

    private static string? EnabledReadiness(ElementState s) => s.Enabled ? null : "element is not enabled";

    private static string? ActionableReadiness(ElementState s) =>
        !s.Visible ? "element is not visible" : !s.Enabled ? "element is not enabled" : null;

    private static string? EditableReadiness(ElementState s) =>
        !s.Visible ? "element is not visible" : !s.Enabled ? "element is not enabled" : !s.Editable ? "element is not editable" : null;
}

/// <summary>A snapshot of an element's state, read in the page.</summary>
internal sealed record ElementState(bool Attached, bool Visible, bool Enabled, bool Editable, bool Checked, string? Value)
{
    public static ElementState Parse(JsonElement value) => new(
        value.GetProperty("attached").GetBoolean(),
        value.GetProperty("visible").GetBoolean(),
        value.GetProperty("enabled").GetBoolean(),
        value.GetProperty("editable").GetBoolean(),
        value.GetProperty("checked").GetBoolean(),
        value.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null);
}

/// <summary>A resolved element, used by actions to address one DOM node.</summary>
internal sealed class ElementHandle
{
    public ElementHandle(Page page, string objectId)
    {
        Page = page;
        ObjectId = objectId;
    }

    public Page Page { get; }

    public string ObjectId { get; }

    public async Task<JsonElement> CallAsync(string functionDeclaration, CancellationToken cancellationToken, params object?[] arguments)
    {
        var result = await Page.CallFunctionAsync(ObjectId, functionDeclaration, arguments, returnByValue: true, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task<T?> CallValueAsync<T>(string functionDeclaration, CancellationToken cancellationToken, params object?[] arguments)
    {
        var result = await CallAsync(functionDeclaration, cancellationToken, arguments).ConfigureAwait(false);
        return Json.ValueOf<T>(result);
    }

    public async Task<ElementState> InspectAsync(CancellationToken cancellationToken)
    {
        var result = await CallAsync("function(){ return window.__sharpwright.inspect(this); }", cancellationToken).ConfigureAwait(false);
        return ElementState.Parse(result.GetProperty("value"));
    }

    public async Task<(double X, double Y, bool Hit)> PointAsync(CancellationToken cancellationToken)
    {
        var result = await CallAsync("function(){ return window.__sharpwright.point(this); }", cancellationToken).ConfigureAwait(false);
        var value = result.GetProperty("value");
        return (value.GetProperty("x").GetDouble(), value.GetProperty("y").GetDouble(), value.GetProperty("hit").GetBoolean());
    }
}
