using System.Text.RegularExpressions;

namespace TNagy.Webwright;

/// <summary>A way to find elements, which waits for them before acting on them. Locators are lazy: they find the
/// elements when used, so they can be kept and reused.</summary>
public interface ILocator
{
    /// <summary>The page this locator searches.</summary>
    IPage Page { get; }

    /// <summary>Finds elements inside the ones this locator matches.</summary>
    ILocator Locate(string selector);

    /// <summary>Elements by their text, inside the ones this locator matches.</summary>
    ILocator GetByText(string text, bool exact = false);

    /// <summary>Elements by their ARIA role, inside the ones this locator matches.</summary>
    ILocator GetByRole(string role, GetByRoleOptions? options = null);

    /// <summary>Elements by their label, inside the ones this locator matches.</summary>
    ILocator GetByLabel(string text, bool exact = false);

    /// <summary>Elements by their placeholder, inside the ones this locator matches.</summary>
    ILocator GetByPlaceholder(string text, bool exact = false);

    /// <summary>Elements by their test id, inside the ones this locator matches.</summary>
    ILocator GetByTestId(string testId);

    /// <summary>Elements by their title, inside the ones this locator matches.</summary>
    ILocator GetByTitle(string text, bool exact = false);

    /// <summary>The first element matched.</summary>
    ILocator First { get; }

    /// <summary>The last element matched.</summary>
    ILocator Last { get; }

    /// <summary>The element at a zero-based index (negative counts from the end).</summary>
    ILocator Nth(int index);

    /// <summary>The matched elements that satisfy <paramref name="options"/>.</summary>
    ILocator Filter(FilterOptions options);

    /// <summary>Each element matched, as its own locator.</summary>
    Task<IReadOnlyList<ILocator>> AllAsync(CancellationToken cancellationToken = default);

    /// <summary>The number of elements matched right now.</summary>
    Task<int> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>The text content of the element, waiting for it.</summary>
    Task<string?> TextContentAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>The rendered text of the element, waiting for it.</summary>
    Task<string?> InnerTextAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>The HTML of the element, waiting for it.</summary>
    Task<string?> InnerHTMLAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>The value of an input, waiting for it.</summary>
    Task<string?> InputValueAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>An attribute of the element, waiting for it.</summary>
    Task<string?> GetAttributeAsync(string name, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>The element's box on the page, waiting for it.</summary>
    Task<BoundingBox?> BoundingBoxAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Whether the element is visible.</summary>
    Task<bool> IsVisibleAsync(CancellationToken cancellationToken = default);

    /// <summary>Whether the element is hidden.</summary>
    Task<bool> IsHiddenAsync(CancellationToken cancellationToken = default);

    /// <summary>Whether the element is enabled.</summary>
    Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default);

    /// <summary>Whether the element is disabled.</summary>
    Task<bool> IsDisabledAsync(CancellationToken cancellationToken = default);

    /// <summary>Whether the element is editable.</summary>
    Task<bool> IsEditableAsync(CancellationToken cancellationToken = default);

    /// <summary>Whether the checkbox or radio button is checked, waiting for it.</summary>
    Task<bool> IsCheckedAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits until the element can be clicked, then clicks it.</summary>
    Task ClickAsync(ClickOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits until the element can be clicked, then double-clicks it.</summary>
    Task DblClickAsync(ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the element, then moves the pointer over it.</summary>
    Task HoverAsync(ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the element, then focuses it.</summary>
    Task FocusAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the element, then fills it with <paramref name="value"/>.</summary>
    Task FillAsync(string value, ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the element, then clears it.</summary>
    Task ClearAsync(ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the element, then types <paramref name="text"/> into it one key at a time.</summary>
    Task TypeAsync(string text, TypeOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the element, then presses a key or chord in it.</summary>
    Task PressAsync(string key, ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the element, then checks it.</summary>
    Task CheckAsync(ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the element, then unchecks it.</summary>
    Task UncheckAsync(ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the element, then sets its checked state.</summary>
    Task SetCheckedAsync(bool checkedState, ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the element, then selects the option with the given value.</summary>
    Task<IReadOnlyList<string>> SelectOptionAsync(string value, ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the element, then scrolls it into view if needed.</summary>
    Task ScrollIntoViewIfNeededAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>A PNG screenshot of the element.</summary>
    Task<byte[]> ScreenshotAsync(ScreenshotOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Finds elements inside the ones this locator matches, by CSS, XPath or text selector.</summary>
    ILocator Locator(string selector);

    /// <summary>Elements by their ARIA role, inside the ones this locator matches.</summary>
    ILocator GetByRole(AriaRole role, GetByRoleOptions? options = null);

    /// <summary>Elements by their label, with options, inside the ones this locator matches.</summary>
    ILocator GetByLabel(string text, GetByLabelOptions options);

    /// <summary>Selects the option of a select element matching this value, label or index. Returns the selected values.</summary>
    Task<IReadOnlyList<string>> SelectOptionAsync(SelectOptionValue option, ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Runs a JavaScript function with the element as its argument and returns its JSON value.</summary>
    Task<System.Text.Json.JsonElement?> EvaluateAsync(string functionDeclaration, CancellationToken cancellationToken = default);

    /// <summary>Runs a JavaScript function with the element and <paramref name="arg"/> and returns its JSON value.</summary>
    Task<System.Text.Json.JsonElement?> EvaluateAsync(string functionDeclaration, object? arg, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>The <c>innerText</c> of every matching element, right now. Does not wait.</summary>
    Task<IReadOnlyList<string>> AllInnerTextsAsync(CancellationToken cancellationToken = default);

    /// <summary>The <c>textContent</c> of every matching element, right now. Does not wait.</summary>
    Task<IReadOnlyList<string>> AllTextContentsAsync(CancellationToken cancellationToken = default);

    /// <summary>Elements matched by both this locator and <paramref name="other"/>.</summary>
    ILocator And(ILocator other);

    /// <summary>
    /// The ARIA snapshot of the element: one line per accessible node, with its role, name and states, children indented.
    /// Use it to assert structure with <see cref="LocatorAssertions.ToMatchAriaSnapshotAsync(string, double?, CancellationToken)"/>.
    /// </summary>
    Task<string> AriaSnapshotAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Removes keyboard focus from the element.</summary>
    Task BlurAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>The document inside this iframe element.</summary>
    FrameLocator ContentFrame { get; }

    /// <summary>
    /// Dispatches a DOM event on the element, without any actionability checks. The event class follows the type
    /// (MouseEvent for "click", KeyboardEvent for "keydown", and so on); it bubbles, is cancelable and composed
    /// unless <paramref name="eventInit"/> says otherwise.
    /// </summary>
    Task DispatchEventAsync(string type, object? eventInit = null, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Drags this element onto <paramref name="target"/> with the mouse. Works for pointer-driven widgets
    /// and for native HTML5 drag and drop (<c>draggable</c> elements).
    /// </summary>
    Task DragToAsync(ILocator target, DragOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>A handle to the element the locator matches now, waiting for there to be one.</summary>
    Task<ElementHandle> ElementHandleAsync(double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Runs a JavaScript function with the element as its argument, e.g. <c>"el =&gt; el.dataset.id"</c>.</summary>
    Task<T?> EvaluateAsync<T>(string functionDeclaration, CancellationToken cancellationToken = default);

    /// <summary>Runs a JavaScript function with the element and <paramref name="arg"/>, e.g. <c>"(el, name) =&gt; el.getAttribute(name)"</c>.</summary>
    Task<T?> EvaluateAsync<T>(string functionDeclaration, object? arg, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Like <see cref="EvaluateAsync{T}(string, object?, double?, CancellationToken)"/>, returning a reference to the result.</summary>
    Task<JSHandle> EvaluateHandleAsync(string functionDeclaration, object? arg = null, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Enters an iframe inside the elements of this locator.</summary>
    FrameLocator FrameLocator(string selector);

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

    /// <summary>Elements whose whitespace-normalized text matches. The expression is evaluated by the page's JavaScript engine.</summary>
    ILocator GetByText(Regex text);

    /// <inheritdoc/>
    ILocator GetByTitle(Regex text);

    /// <summary>Elements matched by this locator, <paramref name="other"/>, or both, in document order.</summary>
    ILocator Or(ILocator other);

    /// <summary>Focuses the element and sends a key press per character, so keyboard handlers run. Prefer <see cref="FillAsync"/> to just set a value.</summary>
    Task PressSequentiallyAsync(string text, TypeOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Selects options of a select element by value or label. Returns the selected values.</summary>
    Task<IReadOnlyList<string>> SelectOptionAsync(string[] values, ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Selects options of a select element, each matching a value, label or index. Returns the selected values.</summary>
    Task<IReadOnlyList<string>> SelectOptionAsync(SelectOptionValue[] options, ActionOptions? actionOptions = null, CancellationToken cancellationToken = default);

    /// <summary>Selects all of the element's text, once it is visible.</summary>
    Task SelectTextAsync(ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Selects the file of an <c>&lt;input type=file&gt;</c>, or of the input a matched label belongs to. The element
    /// need not be visible. An empty list clears the selection.
    /// </summary>
    Task SetInputFilesAsync(string path, double? timeout = null, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="SetInputFilesAsync(string, double?, CancellationToken)"/>
    Task SetInputFilesAsync(IEnumerable<string> paths, double? timeout = null, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="SetInputFilesAsync(string, double?, CancellationToken)"/>
    Task SetInputFilesAsync(FilePayload file, double? timeout = null, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="SetInputFilesAsync(string, double?, CancellationToken)"/>
    Task SetInputFilesAsync(IEnumerable<FilePayload> files, double? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Taps the element with touch input. Requires touch emulation (<see cref="Touchscreen.EnableAsync"/>).</summary>
    Task TapAsync(ActionOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Waits for the element to reach <see cref="WaitForOptions.State"/>.</summary>
    Task WaitForAsync(WaitForOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Simulates a drop of files and data onto the element. See <see cref="Locator.DropAsync"/>.</summary>
    Task DropAsync(DropPayload payload, LocatorDropOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>The ARIA snapshot of the element as JSON. See <see cref="Locator.AriaSnapshotJSONAsync"/>.</summary>
    Task<string> AriaSnapshotJSONAsync(LocatorAriaSnapshotJSONOptions? options = null, CancellationToken cancellationToken = default);
}
