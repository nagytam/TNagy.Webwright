using System.Text.Json;
using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>
/// A lazy reference to one or more elements. Locators re-query the DOM every time they are used, and actions
/// auto-wait until the element is attached, visible, enabled and receiving pointer events.
/// Actions are strict: they fail if the locator matches more than one element. Use <see cref="First"/>, <see cref="Nth"/> or <see cref="Filter"/> to narrow it.
/// </summary>
public sealed partial class Locator : ILocatorScope, ILocator
{
    private readonly IReadOnlyList<LocatorStep> _steps;
    private readonly Frame? _frame; // Where resolution starts; null for the main frame.

    // Set when the locator stands for one element, to run the locator's actions on an element handle.
    private readonly ElementHandle? _element;

    internal Locator(ElementHandle element)
        : this(element.Scope.Page, Array.Empty<LocatorStep>(), element.Scope) => _element = element;

    internal Locator(Page page, IReadOnlyList<LocatorStep> steps, Frame? frame = null)
    {
        Page = page;
        _steps = steps;
        _frame = frame;
    }

    /// <summary>The page the locator searches.</summary>
    public Page Page { get; }

    /// <summary>The document inside this iframe element.</summary>
    public FrameLocator ContentFrame => new(this);

    /// <summary>Enters an iframe inside the elements of this locator.</summary>
    public FrameLocator FrameLocator(string selector) => Locate(selector).ContentFrame;

    /// <summary>A locator that continues inside the iframe this one matches.</summary>
    internal Locator Enter() => Chain(new LocatorStep(LocatorStep.ContentFrameKind));

    // ----- Chaining -----

    // A member cannot be named after its class, so the class offers Locate and the interface forwards to it.
    Locator ILocatorScope.Locator(string selector) => Locate(selector);

    /// <summary>Finds elements inside the elements of this locator.</summary>
    public Locator Locate(string selector) =>
        Chain(LocatorStep.ParseChain(selector, Page.Context.Browser.Selectors.Engines).ToArray());

    /// <inheritdoc/>
    public Locator GetByText(string text, bool exact = false) => Chain(new LocatorStep("text", text, Exact: exact));

    /// <summary>Elements whose whitespace-normalized text matches. The expression is evaluated by the page's JavaScript engine.</summary>
    public Locator GetByText(Regex text) => Chain(new LocatorStep("text") { Pattern = JsRegex.From(text) });

    /// <summary>
    /// Elements with the given ARIA role. Elements hidden from assistive technology are skipped unless
    /// <see cref="GetByRoleOptions.IncludeHidden"/> is set.
    /// </summary>
    public Locator GetByRole(string role, GetByRoleOptions? options = null) =>
        Chain(new LocatorStep("role", Role: role, Name: options?.Name, Exact: options?.Exact ?? false)
        {
            Pattern = options?.NameRegex is { } pattern ? JsRegex.From(pattern) : null,
            IncludeHidden = options?.IncludeHidden ?? false,
            States = RoleStates(options),
        });

    private static IReadOnlyDictionary<string, string>? RoleStates(GetByRoleOptions? options)
    {
        if (options is null)
        {
            return null;
        }

        var states = new Dictionary<string, string>();
        void Add(string key, string? value)
        {
            if (value is not null)
            {
                states[key] = value;
            }
        }

        Add("checked", options.Checked?.ToString().ToLowerInvariant());
        Add("disabled", options.Disabled?.ToString().ToLowerInvariant());
        Add("expanded", options.Expanded?.ToString().ToLowerInvariant());
        Add("level", options.Level?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Add("pressed", options.Pressed?.ToString().ToLowerInvariant());
        Add("selected", options.Selected?.ToString().ToLowerInvariant());
        return states.Count == 0 ? null : states;
    }

    /// <inheritdoc/>
    public Locator GetByLabel(string text, bool exact = false) => Chain(new LocatorStep("label", text, Exact: exact));

    /// <inheritdoc/>
    public Locator GetByLabel(Regex text) => Chain(new LocatorStep("label") { Pattern = JsRegex.From(text) });

    /// <inheritdoc/>
    public Locator GetByPlaceholder(string text, bool exact = false) => Chain(new LocatorStep("placeholder", text, Exact: exact));

    /// <inheritdoc/>
    public Locator GetByPlaceholder(Regex text) => Chain(new LocatorStep("placeholder") { Pattern = JsRegex.From(text) });

    /// <inheritdoc/>
    public Locator GetByAltText(string text, bool exact = false) => Chain(new LocatorStep("alt", text, Exact: exact));

    /// <inheritdoc/>
    public Locator GetByAltText(Regex text) => Chain(new LocatorStep("alt") { Pattern = JsRegex.From(text) });

    /// <inheritdoc/>
    public Locator GetByTestId(string testId) =>
        Chain(new LocatorStep("testid", testId, Exact: true) { Attribute = Page.Context.Browser.Selectors.TestIdAttribute });

    /// <inheritdoc/>
    public Locator GetByTestId(Regex testId) =>
        Chain(new LocatorStep("testid") { Pattern = JsRegex.From(testId), Attribute = Page.Context.Browser.Selectors.TestIdAttribute });

    /// <inheritdoc/>
    public Locator GetByTitle(string text, bool exact = false) => Chain(new LocatorStep("title", text, Exact: exact));

    /// <inheritdoc/>
    public Locator GetByTitle(Regex text) => Chain(new LocatorStep("title") { Pattern = JsRegex.From(text) });

    /// <summary>Matches the first element of the current set.</summary>
    public Locator First => Nth(0);

    /// <summary>Matches the last element of the current set.</summary>
    public Locator Last => Nth(-1);

    /// <summary>Matches the element at <paramref name="index"/> (zero-based; negative counts from the end).</summary>
    public Locator Nth(int index) => Chain(new LocatorStep("nth", Index: index));

    /// <summary>Keeps only the elements that satisfy every condition set in <paramref name="options"/>.</summary>
    public Locator Filter(FilterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var steps = new List<LocatorStep>();
        if (options is { HasText: not null } or { HasTextRegex: not null } or { HasNotText: not null }
            or { HasNotTextRegex: not null } or { Has: not null } or { HasNot: not null })
        {
            steps.Add(new LocatorStep("filter", HasText: options.HasText)
            {
                HasNotText = options.HasNotText,
                HasTextPattern = options.HasTextRegex is { } has ? JsRegex.From(has) : null,
                HasNotTextPattern = options.HasNotTextRegex is { } hasNot ? JsRegex.From(hasNot) : null,
                Has = options.Has is null ? null : StepsOf(options.Has),
                HasNot = options.HasNot is null ? null : StepsOf(options.HasNot),
            });
        }

        if (options.Visible is { } visible)
        {
            steps.Add(new LocatorStep("visible", Value: visible ? "true" : "false"));
        }

        return steps.Count == 0 ? this : Chain(steps.ToArray());
    }

    /// <summary>Elements matched by both this locator and <paramref name="other"/>.</summary>
    public Locator And(Locator other) => Chain(new LocatorStep("and") { Inner = StepsOf(other) });

    /// <summary>Elements matched by this locator, <paramref name="other"/>, or both, in document order.</summary>
    public Locator Or(Locator other) => Chain(new LocatorStep("or") { Inner = StepsOf(other) });

    /// <summary>One locator per element matching right now. Does not wait.</summary>
    public async Task<IReadOnlyList<Locator>> AllAsync(CancellationToken cancellationToken = default)
    {
        var count = await CountAsync(cancellationToken).ConfigureAwait(false);
        return Enumerable.Range(0, count).Select(Nth).ToArray();
    }

    private IReadOnlyList<LocatorStep> StepsOf(Locator other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other.Page != Page)
        {
            throw new ArgumentException("Both locators must belong to the same page.", nameof(other));
        }

        // The page resolves the steps of an inner locator within one document: both must enter the same frames.
        var start = FrameStepCount(_steps);
        var otherStart = FrameStepCount(other._steps);
        if (other._frame != _frame
            || LocatorStep.Serialize(_steps.Take(start)) != LocatorStep.Serialize(other._steps.Take(otherStart)))
        {
            throw new ArgumentException("Both locators must belong to the same frame.", nameof(other));
        }

        return other._steps.Skip(otherStart).ToArray();
    }

    /// <summary>The number of leading steps that are spent entering frames.</summary>
    private static int FrameStepCount(IReadOnlyList<LocatorStep> steps)
    {
        for (var i = steps.Count - 1; i >= 0; i--)
        {
            if (steps[i].Kind == LocatorStep.ContentFrameKind)
            {
                return i + 1;
            }
        }

        return 0;
    }

    private Locator Chain(params LocatorStep[] more) => new(Page, _steps.Concat(more).ToArray(), _frame) { DescribedAs = DescribedAs };

    /// <summary>A short description, for messages.</summary>
    public override string ToString() =>
        _element is not null ? "element handle" : "Locator(" + (_frame is null ? string.Empty : _frame + " >> ") + LocatorStep.Describe(_steps) + ")";

    // ----- Querying -----

    /// <summary>Number of matching elements right now. Does not wait.</summary>
    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        var (count, element) = await ResolveAsync(cancellationToken).ConfigureAwait(false);
        Release(element);
        return count;
    }

    /// <summary>The <c>textContent</c> of every matching element, right now. Does not wait.</summary>
    public Task<IReadOnlyList<string>> AllTextContentsAsync(CancellationToken cancellationToken = default) =>
        ValuesAsync("textContent", cancellationToken);

    /// <summary>The <c>innerText</c> of every matching element, right now. Does not wait.</summary>
    public Task<IReadOnlyList<string>> AllInnerTextsAsync(CancellationToken cancellationToken = default) =>
        ValuesAsync("innerText", cancellationToken);

    // ----- Reads (auto-wait for attachment) -----

    /// <summary>The <c>textContent</c> of the element, waiting for there to be one.</summary>
    public Task<string?> TextContentAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get text content", timeout, (el, ct) => el.CallValueAsync<string>("function(){ return this.textContent; }", ct), cancellationToken);

    /// <summary>The rendered text of the element, waiting for there to be one.</summary>
    public Task<string?> InnerTextAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get inner text", timeout, (el, ct) => el.CallValueAsync<string>("function(){ return this.innerText; }", ct), cancellationToken);

    /// <summary>The <c>innerHTML</c> of the element, waiting for there to be one.</summary>
    public Task<string?> InnerHTMLAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get inner HTML", timeout, (el, ct) => el.CallValueAsync<string>("function(){ return this.innerHTML; }", ct), cancellationToken);

    /// <summary>The value of the form control, waiting for there to be one.</summary>
    public Task<string?> InputValueAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get input value", timeout, (el, ct) => el.CallValueAsync<string>(
            "function(){ if (!('value' in this)) throw new Error('Element does not have a value'); return this.value; }", ct), cancellationToken);

    /// <summary>An attribute of the element, or null when it has none. Waits for the element.</summary>
    public Task<string?> GetAttributeAsync(string name, double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get attribute " + name, timeout, (el, ct) => el.CallValueAsync<string>(
            "function(n){ return this.getAttribute(n); }", ct, name), cancellationToken);

    /// <summary>Where the visible element is, in CSS pixels of the page's viewport.</summary>
    public Task<BoundingBox?> BoundingBoxAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("get bounding box", timeout, VisibleReadiness, async (el, ct) =>
        {
            var rect = await el.CallAsync("function(){ const r = this.getBoundingClientRect(); return { x: r.x, y: r.y, width: r.width, height: r.height }; }", ct).ConfigureAwait(false);
            var value = rect.GetProperty("value");
            var box = new BoundingBox(
                value.GetProperty("x").GetDouble(),
                value.GetProperty("y").GetDouble(),
                value.GetProperty("width").GetDouble(),
                value.GetProperty("height").GetDouble());
            return Attempt<BoundingBox?>.Done(await el.Scope.ToPageBoxAsync(box, ct).ConfigureAwait(false));
        }, cancellationToken);

    /// <summary>Runs a JavaScript function with the element as its argument, e.g. <c>"el =&gt; el.dataset.id"</c>.</summary>
    public Task<T?> EvaluateAsync<T>(string functionDeclaration, CancellationToken cancellationToken = default) =>
        EvaluateAsync<T>(functionDeclaration, null, null, cancellationToken);

    /// <summary>Runs a JavaScript function with the element and <paramref name="arg"/>, e.g. <c>"(el, name) =&gt; el.getAttribute(name)"</c>.</summary>
    public Task<T?> EvaluateAsync<T>(string functionDeclaration, object? arg, double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("evaluate", timeout, null, async (el, ct) =>
        {
            var result = await Script.CallAsync(el.Session, el.ObjectId, functionDeclaration, [el, arg], returnByValue: true, ct).ConfigureAwait(false);
            return Attempt<T?>.Done(Json.ValueOf<T>(result));
        }, cancellationToken);

    /// <summary>Like <see cref="EvaluateAsync{T}(string, object?, double?, CancellationToken)"/>, returning a reference to the result.</summary>
    public Task<JSHandle> EvaluateHandleAsync(string functionDeclaration, object? arg = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("evaluate", timeout, null, async (el, ct) =>
        {
            var result = await Script.CallAsync(el.Session, el.ObjectId, functionDeclaration, [el, arg], returnByValue: false, ct).ConfigureAwait(false);
            return Attempt<JSHandle>.Done(JSHandle.Wrap(el.Session, el.Scope, result));
        }, cancellationToken);

    /// <summary>A handle to the element the locator matches now, waiting for there to be one.</summary>
    public Task<ElementHandle> ElementHandleAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("get element handle", timeout, null, (el, _) => Task.FromResult(Attempt<ElementHandle>.Done(el)), cancellationToken);

    /// <summary>True when the element exists and is visible. Does not wait.</summary>
    public async Task<bool> IsVisibleAsync(CancellationToken cancellationToken = default) =>
        (await InspectOrNullAsync(cancellationToken).ConfigureAwait(false))?.Visible ?? false;

    /// <summary>True when the element is not visible or does not exist. Does not wait.</summary>
    public async Task<bool> IsHiddenAsync(CancellationToken cancellationToken = default) => !await IsVisibleAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>True when the element exists and is enabled. Does not wait.</summary>
    public async Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default) =>
        (await InspectOrNullAsync(cancellationToken).ConfigureAwait(false))?.Enabled ?? false;

    /// <summary>True when the element is disabled or does not exist. Does not wait.</summary>
    public async Task<bool> IsDisabledAsync(CancellationToken cancellationToken = default) => !await IsEnabledAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>True when the element exists, is enabled and is not read-only. Does not wait.</summary>
    public async Task<bool> IsEditableAsync(CancellationToken cancellationToken = default) =>
        (await InspectOrNullAsync(cancellationToken).ConfigureAwait(false))?.Editable ?? false;

    /// <summary>Whether the checkbox or radio button is checked. Waits for the element.</summary>
    public Task<bool> IsCheckedAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("check state", timeout, null, async (el, ct) => Attempt<bool>.Done((await el.InspectAsync(ct).ConfigureAwait(false)).Checked), cancellationToken);

    // ----- Actions (auto-wait for actionability) -----

    /// <summary>Waits until the element can be clicked, then clicks its center.</summary>
    public async Task ClickAsync(ClickOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ClickOptions();
        await PerformAsync("click", options.Timeout, options.Force ? null : ActionableReadiness, async (el, ct) =>
        {
            var point = await el.PointAsync(options.Position, checkStable: !options.Force, ct, scroll: options.Scroll != ScrollMode.None).ConfigureAwait(false);
            if (!options.Force && point.Blocker is { } blocker)
            {
                return Attempt<bool>.Pending(blocker);
            }

            if (!options.Trial)
            {
                await Page.Mouse.ClickAsync(point.X, point.Y, options, ct).ConfigureAwait(false);
            }

            return Attempt<bool>.Done(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Waits until the element can be clicked, then double-clicks it.</summary>
    public Task DblClickAsync(ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        var click = options as ClickOptions;
        return ClickAsync(
            new ClickOptions
            {
                Timeout = options?.Timeout,
                Force = options?.Force ?? false,
                ClickCount = 2,
                Button = click?.Button ?? MouseButton.Left,
                Modifiers = click?.Modifiers.Value ?? KeyModifiers.None,
                Position = click?.Position,
                Trial = click?.Trial ?? false,
                Delay = click?.Delay ?? 0,
            },
            cancellationToken);
    }

    /// <summary>Waits until the element can be hovered, then moves the mouse over it.</summary>
    public async Task HoverAsync(ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ActionOptions();
        await PerformAsync("hover", options.Timeout, options.Force ? null : VisibleReadiness, async (el, ct) =>
        {
            var point = await el.PointAsync(null, checkStable: !options.Force, ct, scroll: options.Scroll != ScrollMode.None).ConfigureAwait(false);
            if (!options.Force && point.Blocker is { } blocker)
            {
                return Attempt<bool>.Pending(blocker);
            }

            await Page.Mouse.MoveAsync(point.X, point.Y, ct).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Pointer travel, in CSS pixels, that is enough for the browser to start a drag.</summary>
    private const int DragThreshold = 8;

    /// <summary>
    /// Drags this element onto <paramref name="target"/> with the mouse. Works for pointer-driven widgets
    /// and for native HTML5 drag and drop (<c>draggable</c> elements).
    /// </summary>
    public async Task DragToAsync(Locator target, DragOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Page != Page)
        {
            throw new ArgumentException("Both locators must belong to the same page.", nameof(target));
        }

        options ??= new DragOptions();
        var pressed = false;
        try
        {
            await PerformAsync("drag", options.Timeout, options.Force ? null : ActionableReadiness, async (el, ct) =>
            {
                var point = await el.PointAsync(options.SourcePosition, checkStable: !options.Force, ct, scroll: options.Scroll != ScrollMode.None).ConfigureAwait(false);
                if (!options.Force && point.Blocker is { } blocker)
                {
                    return Attempt<bool>.Pending(blocker);
                }

                if (!options.Trial)
                {
                    await Page.Mouse.MoveAsync(point.X, point.Y, ct).ConfigureAwait(false);
                    pressed = true;
                    await Page.Mouse.DownAsync(cancellationToken: ct).ConfigureAwait(false);

                    // Chrome starts a native drag only if the pointer first moves while the source is still under it,
                    // so move a little before scrolling to the target.
                    if (await el.CallValueAsync<bool>("function(){ return window.__webwright.mayStartDrag(this); }", ct).ConfigureAwait(false))
                    {
                        await Page.Mouse.MoveAsync(point.X + DragThreshold, point.Y + DragThreshold, ct).ConfigureAwait(false);
                    }
                }

                return Attempt<bool>.Done(true);
            }, cancellationToken).ConfigureAwait(false);

            await target.PerformAsync("drop on", options.Timeout, options.Force ? null : VisibleReadiness, async (el, ct) =>
            {
                var point = await el.PointAsync(options.TargetPosition, checkStable: !options.Force, ct, scroll: options.Scroll != ScrollMode.None).ConfigureAwait(false);
                if (!options.Force && point.Blocker is { } blocker)
                {
                    return Attempt<bool>.Pending(blocker);
                }

                if (!options.Trial)
                {
                    await Page.Mouse.MoveAsync(point.X, point.Y, Math.Max(1, options.Steps), ct).ConfigureAwait(false);
                    await Page.Mouse.UpAsync(cancellationToken: ct).ConfigureAwait(false);
                    pressed = false;
                }

                return Attempt<bool>.Done(true);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (pressed)
            {
                await Page.Mouse.AbortDragAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Taps the element with touch input. Requires touch emulation (<see cref="Touchscreen.EnableAsync"/>).</summary>
    public async Task TapAsync(ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ActionOptions();
        await PerformAsync("tap", options.Timeout, options.Force ? null : ActionableReadiness, async (el, ct) =>
        {
            var point = await el.PointAsync(null, checkStable: !options.Force, ct, scroll: options.Scroll != ScrollMode.None).ConfigureAwait(false);
            if (!options.Force && point.Blocker is { } blocker)
            {
                return Attempt<bool>.Pending(blocker);
            }

            await Page.Touchscreen.TapAsync(point.X, point.Y, ct).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Dispatches a DOM event on the element, without any actionability checks. The event class follows the type
    /// (MouseEvent for "click", KeyboardEvent for "keydown", and so on); it bubbles, is cancelable and composed
    /// unless <paramref name="eventInit"/> says otherwise.
    /// </summary>
    public Task DispatchEventAsync(string type, object? eventInit = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        CallOnElementAsync("dispatch " + type + " on", timeout, "function(t, i){ window.__webwright.dispatchEvent(this, t, i); }", cancellationToken, type, eventInit);

    /// <summary>Removes keyboard focus from the element.</summary>
    public Task BlurAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        CallOnElementAsync("blur", timeout, "function(){ this.blur(); }", cancellationToken);

    /// <summary>Selects all of the element's text, once it is visible.</summary>
    public Task SelectTextAsync(ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ActionOptions();
        return PerformAsync("select text of", options.Timeout, options.Force ? null : VisibleReadiness, async (el, ct) =>
        {
            await el.CallAsync("function(){ window.__webwright.selectText(this); }", ct).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken);
    }

    /// <summary>Focuses the element and sends a key press per character, so keyboard handlers run. Prefer <see cref="FillAsync"/> to just set a value.</summary>
    public async Task PressSequentiallyAsync(string text, TypeOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new TypeOptions();

        // Typing happens once: a failure part way is not retried.
        var typed = false;
        await PerformAsync("type into", options.Timeout, null, async (el, ct) =>
        {
            await el.CallAsync("function(){ this.focus(); return true; }", ct).ConfigureAwait(false);
            if (!typed)
            {
                typed = true;
                // Typing with a delay may rightly take longer than the timeout for finding the element.
                await Page.Keyboard.TypeAsync(text, options.Delay, cancellationToken).ConfigureAwait(false);
            }

            return Attempt<bool>.Done(true);
        }, cancellationToken, tracedValue: text).ConfigureAwait(false);
    }

    private Task CallOnElementAsync(string action, double? timeout, string function, CancellationToken cancellationToken, params object?[] arguments) =>
        PerformAsync(action, timeout, null, async (el, ct) =>
        {
            await el.CallAsync(function, ct, arguments).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken);

    /// <summary>The accessible description the browser computes for the element (from aria-describedby, title, and so on).</summary>
    public Task<string?> AccessibleDescriptionAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get accessible description", timeout,
            async (el, ct) => (await AccessibilityInspector.DescribeElementAsync(el.Scope.Session, el.ObjectId, ct).ConfigureAwait(false)).Description, cancellationToken);

    /// <summary>The message that aria-errormessage points to, while the element is marked aria-invalid. Empty otherwise.</summary>
    public Task<string?> AccessibleErrorMessageAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get accessible error message", timeout, (el, ct) => el.CallValueAsync<string>(
            "function(){ return window.__webwright.errorMessage(this); }", ct), cancellationToken);

    /// <summary>
    /// The ARIA snapshot of the element: one line per accessible node, with its role, name and states, children indented.
    /// Use it to assert structure with <see cref="LocatorAssertions.ToMatchAriaSnapshotAsync(string, double?, CancellationToken)"/>.
    /// </summary>
    public Task<string> AriaSnapshotAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        AriaSnapshotAsync(AriaSnapshotMode.Default, timeout, cancellationToken);

    /// <summary>
    /// The ARIA snapshot of the element. <see cref="AriaSnapshotMode.Ai"/> adds an element reference, such as [ref=e2], to
    /// each node, for use with <see cref="Page.GetByRef"/>.
    /// </summary>
    public Task<string> AriaSnapshotAsync(AriaSnapshotMode mode, double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("aria snapshot", timeout, null, async (el, ct) =>
        {
            var nodes = await el.CallValueAsync<List<AriaNode>>(AriaJson.AriaScript(mode), ct).ConfigureAwait(false);
            return Attempt<string>.Done(AriaSnapshot.Format(nodes ?? new List<AriaNode>()));
        }, cancellationToken);

    /// <summary>The ARIA tree of the single matching element, or null when nothing matches. Does not wait.</summary>
    internal async Task<IReadOnlyList<AriaNode>?> AriaTreeOrNullAsync(CancellationToken cancellationToken)
    {
        var (found, nodes) = await ReadAsync(
            (el, ct) => el.CallValueAsync<List<AriaNode>>("function(){ return window.__webwright.ariaSnapshot(this); }", ct), cancellationToken).ConfigureAwait(false);
        return found ? nodes ?? new List<AriaNode>() : null;
    }

    /// <summary>The accessible role the browser computes for the element (e.g. "button"), exact rather than approximated.</summary>
    public Task<string?> AccessibleRoleAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get accessible role", timeout,
            async (el, ct) => (await AccessibilityInspector.DescribeElementAsync(el.Scope.Session, el.ObjectId, ct).ConfigureAwait(false)).Role, cancellationToken);

    /// <summary>The accessible name the browser computes for the element.</summary>
    public Task<string?> AccessibleNameAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        ReadValueAsync("get accessible name", timeout,
            async (el, ct) => (await AccessibilityInspector.DescribeElementAsync(el.Scope.Session, el.ObjectId, ct).ConfigureAwait(false)).Name, cancellationToken);

    /// <summary>Replaces the value of an input, textarea or contenteditable element and fires input/change events.</summary>
    public async Task FillAsync(string value, ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ActionOptions();
        await PerformAsync("fill", options.Timeout, options.Force ? null : EditableReadiness, async (el, ct) =>
        {
            await el.CallAsync("function(v){ window.__webwright.fill(this, v); return true; }", ct, value).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken, tracedValue: value).ConfigureAwait(false);
    }

    /// <summary>Empties the input or editable element.</summary>
    public Task ClearAsync(ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        FillAsync(string.Empty, options, cancellationToken);

    /// <summary>Focuses the element and types the text key by key.</summary>
    public async Task TypeAsync(string text, TypeOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new TypeOptions();
        await PerformAsync("type into", options.Timeout, options.Force ? null : EditableReadiness, async (el, ct) =>
        {
            await el.CallAsync("function(){ this.focus(); return true; }", ct).ConfigureAwait(false);
            await Page.Keyboard.TypeAsync(text, options.Delay, cancellationToken).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken, tracedValue: text).ConfigureAwait(false);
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
        }, cancellationToken, tracedName: "press", tracedValue: key).ConfigureAwait(false);
    }

    /// <summary>Gives the element keyboard focus.</summary>
    public Task FocusAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("focus", timeout, null, async (el, ct) =>
        {
            await el.CallAsync("function(){ this.focus(); return true; }", ct).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken);

    /// <summary>Checks the checkbox or radio button, clicking it only when needed.</summary>
    public Task CheckAsync(ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        SetCheckedAsync(true, options, cancellationToken);

    /// <summary>Unchecks the checkbox, clicking it only when needed.</summary>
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

            var point = await el.PointAsync(null, checkStable: !options.Force, ct, scroll: options.Scroll != ScrollMode.None).ConfigureAwait(false);
            if (!options.Force && point.Blocker is { } blocker)
            {
                return Attempt<bool>.Pending(blocker);
            }

            await Page.Mouse.ClickAsync(point.X, point.Y, null, ct).ConfigureAwait(false);
            var after = await el.InspectAsync(ct).ConfigureAwait(false);
            if (after.Checked != checkedState)
            {
                throw new WebwrightException("Clicking the element did not change its checked state.");
            }

            return Attempt<bool>.Done(true);
        }, cancellationToken, tracedName: checkedState ? "check" : "uncheck").ConfigureAwait(false);
    }

    /// <summary>Selects the option of a select element with this value or label. Returns the selected values.</summary>
    public Task<IReadOnlyList<string>> SelectOptionAsync(string value, ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        return SelectOptionAsync([value], options, cancellationToken);
    }

    /// <summary>Selects options of a select element by value or label. Returns the selected values.</summary>
    public Task<IReadOnlyList<string>> SelectOptionAsync(string[] values, ActionOptions? options = null, CancellationToken cancellationToken = default) =>
        SelectOptionsWithCriteriaAsync(values, string.Join(", ", values), options, cancellationToken);

    private Task<IReadOnlyList<string>> SelectOptionsWithCriteriaAsync(object[] criteria, string traced, ActionOptions? options, CancellationToken cancellationToken)
    {
        options ??= new ActionOptions();
        return PerformAsync("select option", options.Timeout, options.Force ? null : EnabledReadiness, async (el, ct) =>
        {
            var result = await el.CallAsync("function(v){ return window.__webwright.selectOptions(this, v); }", ct, (object?)criteria).ConfigureAwait(false);
            var selected = result.GetProperty("value").Deserialize<List<string>>(Json.Options) ?? new List<string>();
            return Attempt<IReadOnlyList<string>>.Done(selected);
        }, cancellationToken, tracedValue: traced);
    }

    /// <summary>Scrolls until the element is in the viewport.</summary>
    public Task ScrollIntoViewIfNeededAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync("scroll into view", timeout, null, async (el, ct) =>
        {
            await el.PointAsync(null, checkStable: false, ct).ConfigureAwait(false);
            return Attempt<bool>.Done(true);
        }, cancellationToken);

    /// <summary>Captures this element. <see cref="ScreenshotOptions.Clip"/> and <see cref="ScreenshotOptions.FullPage"/> do not apply.</summary>
    public async Task<byte[]> ScreenshotAsync(ScreenshotOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ScreenshotOptions();
        var bytes = await PerformAsync("take screenshot", options.Timeout, VisibleReadiness, async (el, ct) =>
        {
            var captured = await Page.CaptureAsync(options, async token =>
            {
                await el.PointAsync(null, checkStable: false, token).ConfigureAwait(false);
                var box = await el.ViewportBoxAsync(token).ConfigureAwait(false);

                // The clip is in document coordinates of the main frame.
                var scroll = await Page.ScrollOffsetAsync(token).ConfigureAwait(false);
                return box with { X = box.X + scroll.X, Y = box.Y + scroll.Y };
            }, ct).ConfigureAwait(false);
            return Attempt<byte[]>.Done(captured);
        }, cancellationToken).ConfigureAwait(false);

        if (options.Path is { } path)
        {
            await File.WriteAllBytesAsync(path, bytes, cancellationToken).ConfigureAwait(false);
        }

        return bytes;
    }

    /// <summary>Waits for the element to reach <see cref="WaitForOptions.State"/>.</summary>
    public Task WaitForAsync(WaitForOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new WaitForOptions();
        var state = options.State.Value;
        return Waiter.PollAsync(
            ct => SafeAsync(async token =>
            {
                var (count, element) = await ResolveAsync(token).ConfigureAwait(false);
                using var owned = Lease(element);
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

                var visible = (await element!.InspectAsync(token).ConfigureAwait(false)).Visible;
                var satisfied = state == WaitForState.Visible ? visible : !visible;
                return satisfied ? Attempt<bool>.Done(true) : Attempt<bool>.Pending(visible ? "element is visible" : "element is not visible");
            }, ct),
            options.Timeout ?? Page.DefaultTimeout,
            $"waiting for {this} to be {state.ToString().ToLowerInvariant()}",
            cancellationToken);
    }

    // ----- Internals shared with assertions -----

    /// <summary>Returns the element state, or null when no element matches. Throws in strict mode when several match.</summary>
    internal async Task<ElementSnapshot?> InspectOrNullAsync(CancellationToken cancellationToken)
    {
        var (count, element) = await ResolveAsync(cancellationToken).ConfigureAwait(false);
        using var owned = Lease(element);
        EnsureSingle(count);
        return count == 0 ? null : await element!.InspectAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a value from the single matching element. Found is false when nothing matches.</summary>
    internal async Task<(bool Found, T? Value)> ReadAsync<T>(Func<ElementHandle, CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        var (count, element) = await ResolveAsync(cancellationToken).ConfigureAwait(false);
        using var owned = Lease(element);
        EnsureSingle(count);
        if (count == 0)
        {
            return (false, default);
        }

        return (true, await read(element!, cancellationToken).ConfigureAwait(false));
    }

    internal Task<IReadOnlyList<string>> ValuesAsync(string property, CancellationToken cancellationToken) =>
        ListAsync(spec => $"values({spec}, {JsonSerializer.Serialize(property)})", cancellationToken);

    /// <summary>The normalized text of every matching element, as used by assertions.</summary>
    internal Task<IReadOnlyList<string>> NormalizedTextsAsync(CancellationToken cancellationToken) =>
        ListAsync(spec => $"texts({spec})", cancellationToken);

    private Task<IReadOnlyList<string>> ListAsync(Func<string, string> call, CancellationToken cancellationToken) =>
        InFramesAsync<IReadOnlyList<string>>(() => ListInTargetAsync(call, cancellationToken), Array.Empty<string>());

    /// <summary>
    /// A frame that is navigating has no document for a moment; a locator that enters one then matches nothing.
    /// </summary>
    private async Task<T> InFramesAsync<T>(Func<Task<T>> read, T nothing)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (CdpException) when (_frame is not null || FrameStepCount(_steps) > 0)
        {
            return nothing;
        }
    }

    private async Task<IReadOnlyList<string>> ListInTargetAsync(Func<string, string> call, CancellationToken cancellationToken)
    {
        if (await TargetAsync(cancellationToken).ConfigureAwait(false) is not var (frame, spec))
        {
            return Array.Empty<string>();
        }

        var remote = await frame.CallEngineAsync(call(spec), returnByValue: true, cancellationToken).ConfigureAwait(false);
        return Json.ValueOf<List<string>>(remote) ?? new List<string>();
    }

    /// <summary>Resolves the chain. The element is set only when exactly one matches.</summary>
    internal Task<(int Count, ElementHandle? Element)> ResolveAsync(CancellationToken cancellationToken) =>
        InFramesAsync(() => ResolveInTargetAsync(cancellationToken), (0, null));

    private async Task<(int Count, ElementHandle? Element)> ResolveInTargetAsync(CancellationToken cancellationToken)
    {
        if (_element is not null)
        {
            // The element may come from a document that missed the injected engine.
            var engine = await _element.Scope.EvaluateRemoteAsync("!!window.__webwright", returnByValue: true, cancellationToken).ConfigureAwait(false);
            if (!Json.ValueOf<bool>(engine))
            {
                await _element.Scope.EnsureEngineAsync(cancellationToken).ConfigureAwait(false);
            }

            return (1, _element);
        }

        return await TargetAsync(cancellationToken).ConfigureAwait(false) is var (frame, spec)
            ? await QueryAsync(frame, spec, cancellationToken).ConfigureAwait(false)
            : (0, null);
    }

    private static async Task<(int Count, ElementHandle? Element)> QueryAsync(Frame frame, string spec, CancellationToken cancellationToken)
    {
        var remote = await frame.CallEngineAsync($"query({spec})", returnByValue: false, cancellationToken).ConfigureAwait(false);
        return remote.TryGetProperty("objectId", out var objectId)
            ? (1, new ElementHandle(frame, objectId.GetString()!))
            : (remote.GetProperty("value").GetInt32(), null);
    }

    /// <summary>
    /// Enters the frames named by the chain and returns the document to query with the remaining steps,
    /// or null while one of the iframes does not exist.
    /// </summary>
    private async Task<(Frame Frame, string Spec)?> TargetAsync(CancellationToken cancellationToken)
    {
        var frame = _frame ?? Page.MainFrame;
        var start = 0;
        for (var i = 0; i < _steps.Count; i++)
        {
            if (_steps[i].Kind != LocatorStep.ContentFrameKind)
            {
                continue;
            }

            var spec = LocatorStep.Serialize(_steps.Skip(start).Take(i - start));
            var (count, element) = await QueryAsync(frame, spec, cancellationToken).ConfigureAwait(false);
            using var owned = Lease(element);
            EnsureSingle(count);
            if (element is null
                || await Page.ContentFrameAsync(frame, element.ObjectId, cancellationToken).ConfigureAwait(false) is not { } child)
            {
                return null;
            }

            frame = child;
            start = i + 1;
        }

        return (frame, LocatorStep.Serialize(_steps.Skip(start)));
    }

    /// <summary>
    /// A handle keeps its node alive in the page until it is released, so those a locator made for itself are
    /// released as soon as it is done with them.
    /// </summary>
    internal void Release(ElementHandle? element)
    {
        if (element is not null && !ReferenceEquals(element, _element))
        {
            _ = Script.ReleaseAsync(element.Session, element.ObjectId);
        }
    }

    internal HandleLease Lease(ElementHandle? element) => new(this, element);

    internal readonly struct HandleLease(Locator owner, ElementHandle? element) : IDisposable
    {
        public void Dispose() => owner.Release(element);
    }

    private void EnsureSingle(int count)
    {
        if (count > 1)
        {
            throw new StrictModeViolationException(
                $"strict mode violation: {this} resolved to {count} elements. Use First, Nth() or Filter() to pick one.");
        }
    }

    private Task<T?> ReadValueAsync<T>(string action, double? timeout, Func<ElementHandle, CancellationToken, Task<T?>> read, CancellationToken cancellationToken) =>
        PerformAsync<T?>(action, timeout, null, async (el, token) => Attempt<T?>.Done(await read(el, token).ConfigureAwait(false)), cancellationToken);

    // tracedValue is what a trace shows of the argument; it is withheld for password fields.
    private async Task<T> PerformAsync<T>(
        string action,
        double? timeout,
        Func<ElementSnapshot, string?>? readiness,
        Func<ElementHandle, CancellationToken, Task<Attempt<T>>> perform,
        CancellationToken cancellationToken,
        string? tracedName = null,
        string? tracedValue = null)
    {
        var trace = Page.Context.Tracing.Session;
        var entry = trace?.Begin(Page, tracedName ?? action, ToString(), tracedValue is null ? null : Redacted);
        var secret = tracedValue is not null;
        try
        {
            var result = await Waiter.PollAsync(ct => SafeAsync(async token =>
        {
            var (count, handle) = await ResolveAsync(token).ConfigureAwait(false);
            if (count == 0)
            {
                return await BlockedAsync<T>("element(s) not found", token).ConfigureAwait(false);
            }

            // Kept only when the handle itself is the result.
            using var owned = Lease(typeof(T) == typeof(ElementHandle) ? null : handle);

            EnsureSingle(count);
            if (entry is not null && secret)
            {
                secret = await handle!.CallValueAsync<bool>("function(){ return window.__webwright.isSecret(this); }", token).ConfigureAwait(false);

                // Of a password field only the names of keys such as Enter are kept.
                entry.Value = !secret || (action.StartsWith("press ", StringComparison.Ordinal) && !IsTypedCharacter(tracedValue!))
                    ? tracedValue
                    : Redacted;
            }

            if (readiness is not null)
            {
                var state = await handle!.InspectAsync(token).ConfigureAwait(false);
                var reason = readiness(state);
                if (reason is not null)
                {
                    return await BlockedAsync<T>(reason, token).ConfigureAwait(false);
                }
            }

            await Page.ScreencastOrCreate.AnnotateActionAsync(handle!, action, token).ConfigureAwait(false);
            var attempt = await perform(handle!, token).ConfigureAwait(false);
            return attempt.IsDone ? attempt : await BlockedAsync<T>(attempt.State, token).ConfigureAwait(false);
        }, ct), timeout ?? Page.DefaultTimeout, $"{action} {this}", cancellationToken).ConfigureAwait(false);
            await Page.Context.Browser.SlowMoAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (Exception ex) when (entry is not null)
        {
            entry.Error = secret && action.StartsWith("press ", StringComparison.Ordinal)
                ? ex.Message.Replace(action, "press " + Redacted, StringComparison.Ordinal)
                : ex.Message;
            throw;
        }
        finally
        {
            if (entry is not null)
            {
                await trace!.EndAsync(Page, entry).ConfigureAwait(false);
            }
        }
    }

    // An attempt that cannot proceed gives the locator handlers a chance to clear the way, such as a cookie banner.
    private async Task<Attempt<T>> BlockedAsync<T>(string reason, CancellationToken cancellationToken) =>
        await Page.RunLocatorHandlersAsync(cancellationToken).ConfigureAwait(false)
            ? Attempt<T>.Pending("a locator handler ran")
            : Attempt<T>.Pending(reason);

    private const string Redacted = "***";

    private static bool IsTypedCharacter(string key) => key.Length == 1 || (key.Length > 1 && key[^2] == '+');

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

    private static string? VisibleReadiness(ElementSnapshot s) => s.Visible ? null : "element is not visible";

    private static string? EnabledReadiness(ElementSnapshot s) => s.Enabled ? null : "element is not enabled";

    private static string? ActionableReadiness(ElementSnapshot s) =>
        !s.Visible ? "element is not visible" : !s.Enabled ? "element is not enabled" : null;

    private static string? EditableReadiness(ElementSnapshot s) =>
        !s.Visible ? "element is not visible" : !s.Enabled ? "element is not enabled" : !s.Editable ? "element is not editable" : null;
}

/// <summary>A snapshot of an element's state, read in the page.</summary>
internal sealed record ElementSnapshot(bool Attached, bool Visible, bool Enabled, bool Editable, bool Checked, string? Value)
{
    public static ElementSnapshot Parse(JsonElement value) => new(
        value.GetProperty("attached").GetBoolean(),
        value.GetProperty("visible").GetBoolean(),
        value.GetProperty("enabled").GetBoolean(),
        value.GetProperty("editable").GetBoolean(),
        value.GetProperty("checked").GetBoolean(),
        value.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null);
}

/// <summary>A viewport point on an element, and whether input sent there would reach it.</summary>
internal readonly record struct ActionPoint(double X, double Y, bool Hit, bool Stable)
{
    /// <summary>Why the element cannot receive input yet, or null when it can.</summary>
    public string? Blocker =>
        !Stable ? "element is not stable" : !Hit ? "element is outside the viewport or obscured by another element" : null;
}
