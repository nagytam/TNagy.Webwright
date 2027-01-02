using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Thrown when an assertion does not hold before its timeout.</summary>
public sealed class AssertionException : WebwrightException
{
    private readonly List<string> _attachments = new();

    /// <summary>Creates the exception with a description of what did not hold.</summary>
    public AssertionException(string message) : base(message) { }

    /// <summary>
    /// The files saved for this failure (screenshot, trace, HAR), when <see cref="Assertions.FailureArtifacts"/> is set.
    /// An entry in parentheses says why a file could not be saved.
    /// </summary>
    public IReadOnlyList<string> Attachments
    {
        get
        {
            lock (_attachments)
            {
                return _attachments.ToArray();
            }
        }
    }

    internal void Attach(string path)
    {
        lock (_attachments)
        {
            _attachments.Add(path);
        }
    }
}

/// <summary>Entry point for web-first assertions that retry until they pass. Mirrors Playwright's <c>expect</c>.</summary>
public static class Assertions
{
    /// <summary>Default timeout in milliseconds for assertions (Playwright's default is 5 seconds).</summary>
    public static double DefaultTimeout { get; set; } = 5_000;

    /// <summary>
    /// When set, a failing page or locator assertion saves the screenshot, trace and HAR that the options you give
    /// selects, and lists the files in <see cref="AssertionException.Attachments"/>. Null, the default, saves nothing.
    /// </summary>
    public static FailureArtifactOptions? FailureArtifacts { get; set; }

    /// <summary>Sets <see cref="DefaultTimeout"/>, in milliseconds, as Playwright's <c>SetDefaultExpectTimeout</c> does.</summary>
    public static void SetDefaultExpectTimeout(double milliseconds) => DefaultTimeout = milliseconds;

    /// <summary>Assertions about the located element; each retries until it holds or times out.</summary>
    public static LocatorAssertions Expect(Locator locator)
    {
        ArgumentNullException.ThrowIfNull(locator);
        return new LocatorAssertions(locator, negated: false, soft: null);
    }

    /// <summary>Assertions about the page; each retries until it holds or times out.</summary>
    public static PageAssertions Expect(Page page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return new PageAssertions(page, negated: false, soft: null);
    }

    /// <inheritdoc cref="Expect(Locator)"/>
    /// <exception cref="ArgumentException"><paramref name="locator"/> is not one of this library's locators.</exception>
    public static LocatorAssertions Expect(ILocator locator) => Expect(Concrete.Of<Locator>(locator, nameof(locator)));

    /// <inheritdoc cref="Expect(Page)"/>
    /// <exception cref="ArgumentException"><paramref name="page"/> is not one of this library's pages.</exception>
    public static PageAssertions Expect(IPage page) => Expect(Concrete.Of<Page>(page, nameof(page)));

    /// <summary>Retries <paramref name="probe"/> until it reports a match whose polarity equals the expectation.</summary>
    internal static async Task VerifyAsync(
        string description,
        double? timeout,
        Func<CancellationToken, Task<(bool? Matched, string Actual)>> probe,
        bool negated,
        CancellationToken cancellationToken,
        Page? page = null)
    {
        var ms = timeout ?? DefaultTimeout;
        try
        {
            await VerifyPollAsync(description, ms, probe, negated, cancellationToken).ConfigureAwait(false);
        }
        catch (AssertionException failure) when (page is not null && FailureArtifacts is { } options)
        {
            await FailureCapture.CaptureAsync(page, failure, options).ConfigureAwait(false);
            throw;
        }
    }

    private static Task VerifyPollAsync(
        string description,
        double ms,
        Func<CancellationToken, Task<(bool? Matched, string Actual)>> probe,
        bool negated,
        CancellationToken cancellationToken) =>
        Waiter.PollAsync<bool>(async ct =>
        {
            bool? matched;
            string actual;
            try
            {
                (matched, actual) = await probe(ct).ConfigureAwait(false);
            }
            catch (CdpException ex)
            {
                // The document or element went away while it was being read, for example during a navigation.
                return Attempt<bool>.Pending("not available: " + ex.Message);
            }

            // Matched == null means the element was not found, which never satisfies an assertion (even a negated one).
            var pass = matched.HasValue && matched.Value != negated;
            return pass
                ? Attempt<bool>.Done(true)
                : Attempt<bool>.Pending(actual);
        }, ms, description, cancellationToken, onTimeout: message => new AssertionException($"{description} failed\n{message}"));

    /// <summary>Verifies, recording a failure in <paramref name="soft"/> instead of throwing when one is given.</summary>
    internal static async Task VerifyAsync(
        string description,
        double? timeout,
        Func<CancellationToken, Task<(bool? Matched, string Actual)>> probe,
        bool negated,
        SoftAssertions? soft,
        CancellationToken cancellationToken,
        Page? page = null)
    {
        try
        {
            await VerifyAsync(description, timeout, probe, negated, cancellationToken, page).ConfigureAwait(false);
        }
        catch (AssertionException failure) when (soft is not null)
        {
            soft.Record(failure);
        }
    }

    internal static string Normalize(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
}

/// <summary>
/// Soft assertions: a failure is recorded and the test carries on. Call <see cref="AssertAll"/> at the end
/// to fail with everything that was collected. Mirrors Playwright's <c>expect.soft</c>.
/// </summary>
public sealed class SoftAssertions
{
    private readonly List<AssertionException> _failures = new();

    /// <summary>The failures recorded so far.</summary>
    public IReadOnlyList<AssertionException> Failures
    {
        get
        {
            lock (_failures)
            {
                return _failures.ToArray();
            }
        }
    }

    /// <summary>Like <see cref="Assertions.Expect(Locator)"/>, recording a failure instead of throwing.</summary>
    public LocatorAssertions Expect(Locator locator)
    {
        ArgumentNullException.ThrowIfNull(locator);
        return new LocatorAssertions(locator, negated: false, this);
    }

    /// <summary>Like <see cref="Assertions.Expect(Page)"/>, recording a failure instead of throwing.</summary>
    public PageAssertions Expect(Page page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return new PageAssertions(page, negated: false, this);
    }

    /// <inheritdoc cref="Assertions.Expect(ILocator)"/>
    public LocatorAssertions Expect(ILocator locator) => Expect(Concrete.Of<Locator>(locator, nameof(locator)));

    /// <inheritdoc cref="Assertions.Expect(IPage)"/>
    public PageAssertions Expect(IPage page) => Expect(Concrete.Of<Page>(page, nameof(page)));

    /// <summary>Throws an <see cref="AssertionException"/> listing every recorded failure, if there is any.</summary>
    public void AssertAll()
    {
        var failures = Failures;
        if (failures.Count > 0)
        {
            throw new AssertionException(
                $"{failures.Count} soft assertion(s) failed:\n" + string.Join("\n\n", failures.Select((f, i) => $"{i + 1}) {f.Message}")));
        }
    }

    internal void Record(AssertionException failure)
    {
        lock (_failures)
        {
            _failures.Add(failure);
        }
    }
}

/// <summary>Assertions about a <see cref="Locator"/>.</summary>
public sealed partial class LocatorAssertions
{
    private readonly Locator _locator;
    private readonly bool _negated;
    private readonly SoftAssertions? _soft;

    internal LocatorAssertions(Locator locator, bool negated, SoftAssertions? soft)
    {
        _locator = locator;
        _negated = negated;
        _soft = soft;
    }

    /// <summary>Inverts the next assertion.</summary>
    public LocatorAssertions Not => new(_locator, !_negated, _soft);

    private string Name(string assertion) => $"expect({_locator}).{(_negated ? "not." : string.Empty)}{assertion}";

    /// <summary>The element is visible.</summary>
    public Task ToBeVisibleAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toBeVisible()", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            return (state?.Visible ?? false, state is null ? "element not found" : state.Visible ? "visible" : "not visible");
        }, cancellationToken);

    /// <summary>The element is not visible, or is not there.</summary>
    public Task ToBeHiddenAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toBeHidden()", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            return (state is null || !state.Visible, state is null ? "element not found" : state.Visible ? "visible" : "hidden");
        }, cancellationToken);

    /// <summary>The element is in the document, visible or not.</summary>
    public Task ToBeAttachedAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toBeAttached()", timeout, async ct =>
        {
            var count = await _locator.CountAsync(ct).ConfigureAwait(false);
            return (count == 1, count == 0 ? "not attached" : $"attached ({count})");
        }, cancellationToken);

    /// <summary>The element is enabled.</summary>
    public Task ToBeEnabledAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toBeEnabled()", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            return (state is null ? null : state.Enabled, state is null ? "element not found" : state.Enabled ? "enabled" : "disabled");
        }, cancellationToken);

    /// <summary>The element is disabled.</summary>
    public Task ToBeDisabledAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toBeDisabled()", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            return (state is null ? null : !state.Enabled, state is null ? "element not found" : state.Enabled ? "enabled" : "disabled");
        }, cancellationToken);

    /// <summary>The element is enabled and not read-only.</summary>
    public Task ToBeEditableAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toBeEditable()", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            return (state is null ? null : state.Editable, state is null ? "element not found" : state.Editable ? "editable" : "not editable");
        }, cancellationToken);

    /// <summary>The checkbox or radio button is checked.</summary>
    public Task ToBeCheckedAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toBeChecked()", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            return (state is null ? null : state.Checked, state is null ? "element not found" : state.Checked ? "checked" : "not checked");
        }, cancellationToken);

    /// <summary>The whole text of the element equals or matches this; runs of whitespace count as one space.</summary>
    public Task ToHaveTextAsync(string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        ToHaveTextAsync(Assertions.Normalize(expected), timeout, actual => actual == Assertions.Normalize(expected), $"\"{expected}\"", cancellationToken);

    /// <summary>The whole text of the element equals or matches this; runs of whitespace count as one space.</summary>
    public Task ToHaveTextAsync(Regex expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        ToHaveTextAsync(expected.ToString(), timeout, actual => expected.IsMatch(actual), expected.ToString(), cancellationToken);

    /// <summary>The text of the element contains this; runs of whitespace count as one space.</summary>
    public Task ToContainTextAsync(string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        ToContainTextInternalAsync(timeout, actual => actual.Contains(Assertions.Normalize(expected), StringComparison.Ordinal), $"\"{expected}\"", "toContainText", cancellationToken);

    /// <summary>The text of the element contains this; runs of whitespace count as one space.</summary>
    public Task ToContainTextAsync(Regex expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        ToContainTextInternalAsync(timeout, actual => expected.IsMatch(actual), expected.ToString(), "toContainText", cancellationToken);

    /// <summary>The value of the form control.</summary>
    public Task ToHaveValueAsync(string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify($"toHaveValue(\"{expected}\")", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            if (state is null)
            {
                return (null, "element not found");
            }

            return (state.Value == expected, $"\"{state.Value}\"");
        }, cancellationToken);

    /// <summary>The value of the form control.</summary>
    public Task ToHaveValueAsync(Regex expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify($"toHaveValue({expected})", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            if (state is null)
            {
                return (null, "element not found");
            }

            return (expected.IsMatch(state.Value ?? string.Empty), $"\"{state.Value}\"");
        }, cancellationToken);

    /// <summary>The element has the attribute, with a value that equals or matches.</summary>
    public Task ToHaveAttributeAsync(string name, string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify($"toHaveAttribute(\"{name}\", \"{expected}\")", timeout, async ct =>
        {
            var (found, actual) = await _locator.ReadAsync(
                (el, token) => el.CallValueAsync<string>("function(n){ return this.getAttribute(n); }", token, name), ct).ConfigureAwait(false);
            if (!found)
            {
                return (null, "element not found");
            }

            return (actual == expected, actual is null ? "attribute missing" : $"\"{actual}\"");
        }, cancellationToken);

    /// <summary>The element has the attribute, with a value that equals or matches.</summary>
    public Task ToHaveAttributeAsync(string name, Regex expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify($"toHaveAttribute(\"{name}\", {expected})", timeout, async ct =>
        {
            var (found, actual) = await _locator.ReadAsync(
                (el, token) => el.CallValueAsync<string>("function(n){ return this.getAttribute(n); }", token, name), ct).ConfigureAwait(false);
            if (!found)
            {
                return (null, "element not found");
            }

            return (actual is not null && expected.IsMatch(actual), actual is null ? "attribute missing" : $"\"{actual}\"");
        }, cancellationToken);

    /// <summary>The selected options of a multiple select have exactly these values, in document order.</summary>
    public Task ToHaveValuesAsync(IEnumerable<string> expected, double? timeout = null, CancellationToken cancellationToken = default)
    {
        var wanted = expected.ToArray();
        return VerifyElement(
            $"toHaveValues({DescribeList(wanted)})",
            timeout,
            cancellationToken,
            "function(){ if (this.tagName !== 'SELECT' || !this.multiple) throw new Error('Element is not a multiple select'); return Array.from(this.selectedOptions, o => o.value); }",
            (string[]? actual) => actual is not null && actual.SequenceEqual(wanted, StringComparer.Ordinal));
    }

    /// <summary>The locator matches this many elements.</summary>
    public Task ToHaveCountAsync(int expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify($"toHaveCount({expected})", timeout, async ct =>
        {
            var count = await _locator.CountAsync(ct).ConfigureAwait(false);
            return (count == expected, count.ToString());
        }, cancellationToken);

    /// <summary>The element has this class among its classes; it may have others.</summary>
    public Task ToContainClassAsync(string expectedClass, double? timeout = null, CancellationToken cancellationToken = default) =>
        ToContainClassAsync(new[] { expectedClass }, timeout, cancellationToken);

    /// <summary>The element has every one of these classes; it may have others.</summary>
    public Task ToContainClassAsync(IEnumerable<string> expectedClasses, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedClasses);
        var expected = expectedClasses.ToArray();
        return Verify($"toContainClass({string.Join(", ", expected.Select(c => $"\"{c}\""))})", timeout, async ct =>
        {
            var (found, classes) = await _locator.ReadAsync(
                (el, token) => el.CallValueAsync<string>("function(){ return this.getAttribute('class') || ''; }", token), ct).ConfigureAwait(false);
            if (!found)
            {
                return (null, "element not found");
            }

            var tokens = (classes ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return (expected.All(c => tokens.Contains(c)), $"\"{classes}\"");
        }, cancellationToken);
    }

    /// <summary>One of the element's classes is this one; it may have others.</summary>
    public Task ToHaveClassAsync(string expectedClass, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify($"toHaveClass(\"{expectedClass}\")", timeout, async ct =>
        {
            var (found, classes) = await _locator.ReadAsync(
                (el, token) => el.CallValueAsync<string>("function(){ return this.getAttribute('class') || ''; }", token), ct).ConfigureAwait(false);
            if (!found)
            {
                return (null, "element not found");
            }

            var tokens = (classes ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return (tokens.Contains(expectedClass), $"\"{classes}\"");
        }, cancellationToken);

    /// <summary>The locator matches exactly these many elements, with these texts in order.</summary>
    public Task ToHaveTextAsync(IEnumerable<string> expected, double? timeout = null, CancellationToken cancellationToken = default)
    {
        var wanted = expected.Select(Assertions.Normalize).ToArray();
        return VerifyTexts($"toHaveText({DescribeList(wanted)})", timeout, actual => actual.SequenceEqual(wanted, StringComparer.Ordinal), cancellationToken);
    }

    /// <summary>The locator matches as many elements as there are patterns, and their texts match them in order.</summary>
    public Task ToHaveTextAsync(IEnumerable<Regex> expected, double? timeout = null, CancellationToken cancellationToken = default)
    {
        var wanted = expected.ToArray();
        return VerifyTexts(
            $"toHaveText([{string.Join(", ", wanted.Select(r => r.ToString()))}])",
            timeout,
            actual => actual.Count == wanted.Length && actual.Zip(wanted).All(pair => pair.Second.IsMatch(pair.First)), cancellationToken);
    }

    /// <summary>Each expected text is contained in a different matching element, in the same order.</summary>
    public Task ToContainTextAsync(IEnumerable<string> expected, double? timeout = null, CancellationToken cancellationToken = default)
    {
        var wanted = expected.Select(Assertions.Normalize).ToArray();
        return VerifyTexts(
            $"toContainText({DescribeList(wanted)})",
            timeout,
            actual => ContainsInOrder(actual, wanted, (text, part) => text.Contains(part, StringComparison.Ordinal)), cancellationToken);
    }

    /// <summary>Each pattern matches a different element's text, in the same order.</summary>
    public Task ToContainTextAsync(IEnumerable<Regex> expected, double? timeout = null, CancellationToken cancellationToken = default)
    {
        var wanted = expected.ToArray();
        return VerifyTexts(
            $"toContainText([{string.Join(", ", wanted.Select(r => r.ToString()))}])",
            timeout,
            actual => ContainsInOrder(actual, wanted, (text, pattern) => pattern.IsMatch(text)), cancellationToken);
    }

    /// <summary>The id of the element.</summary>
    public Task ToHaveIdAsync(string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyElement($"toHaveId(\"{expected}\")", timeout, cancellationToken, "function(){ return this.getAttribute('id') || ''; }", (string? id) => id == expected);

    /// <summary>The id of the element.</summary>
    public Task ToHaveIdAsync(Regex expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyElement($"toHaveId({expected})", timeout, cancellationToken, "function(){ return this.getAttribute('id') || ''; }", (string? id) => expected.IsMatch(id ?? string.Empty));

    /// <summary>The computed value of a CSS property, e.g. ("color", "rgb(255, 0, 0)").</summary>
    public Task ToHaveCSSAsync(string name, string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyElement($"toHaveCSS(\"{name}\", \"{expected}\")", timeout, cancellationToken, CssFunction, (string? value) => value == expected, name);

    /// <summary>The computed value of a CSS property matches.</summary>
    public Task ToHaveCSSAsync(string name, Regex expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyElement($"toHaveCSS(\"{name}\", {expected})", timeout, cancellationToken, CssFunction, (string? value) => expected.IsMatch(value ?? string.Empty), name);

    /// <summary>A JavaScript property of the element equals <paramref name="expected"/>, compared as JSON.</summary>
    public Task ToHaveJSPropertyAsync(string name, object? expected, double? timeout = null, CancellationToken cancellationToken = default)
    {
        var wanted = JsonSerializer.SerializeToNode(expected);
        var shown = wanted?.ToJsonString() ?? "null";
        return Verify($"toHaveJSProperty(\"{name}\", {shown})", timeout, async ct =>
        {
            var (found, result) = await _locator.ReadAsync(
                (el, token) => el.CallAsync("function(n){ return this[n]; }", token, name), ct).ConfigureAwait(false);
            if (!found)
            {
                return (null, "element not found");
            }

            if (result.GetProperty("type").GetString() == "undefined")
            {
                return (false, "undefined");
            }

            var actual = result.TryGetProperty("value", out var value) ? JsonNode.Parse(value.GetRawText()) : null;
            return (JsonNode.DeepEquals(actual, wanted), actual?.ToJsonString() ?? "null");
        }, cancellationToken);
    }

    /// <summary>The element is the focused one in its document or shadow root.</summary>
    public Task ToBeFocusedAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyElement("toBeFocused()", timeout, cancellationToken, "function(){ return window.__webwright.isFocused(this); }", (bool focused) => focused);

    /// <summary>An input with no value, or an element with no text.</summary>
    public Task ToBeEmptyAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyElement("toBeEmpty()", timeout, cancellationToken, "function(){ return window.__webwright.isEmpty(this); }", (bool empty) => empty);

    /// <summary>The element intersects the viewport; with <paramref name="ratio"/> above zero, at least that fraction of it does.</summary>
    public Task ToBeInViewportAsync(double? timeout = null, double ratio = 0, CancellationToken cancellationToken = default) =>
        VerifyElement(
            ratio > 0 ? $"toBeInViewport(ratio: {ratio})" : "toBeInViewport()",
            timeout, cancellationToken,
            "function(){ return window.__webwright.viewportRatio(this); }",
            (double visible) => visible > 0 && visible >= ratio - 1e-6);

    /// <summary>The element has this accessible role, as the browser computes it (e.g. "button").</summary>
    public Task ToHaveRoleAsync(string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyText($"toHaveRole(\"{expected}\")", timeout, Described(d => d.Role), actual => actual == expected, cancellationToken);

    /// <summary>The element's accessible name equals the text.</summary>
    public Task ToHaveAccessibleNameAsync(string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyText($"toHaveAccessibleName(\"{expected}\")", timeout, Described(d => d.Name), actual => actual == expected, cancellationToken);

    /// <summary>The element's accessible name matches the expression.</summary>
    public Task ToHaveAccessibleNameAsync(Regex expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyText($"toHaveAccessibleName({expected})", timeout, Described(d => d.Name), expected.IsMatch, cancellationToken);

    /// <summary>The element's accessible description equals the text.</summary>
    public Task ToHaveAccessibleDescriptionAsync(string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyText($"toHaveAccessibleDescription(\"{expected}\")", timeout, Described(d => d.Description), actual => actual == expected, cancellationToken);

    /// <summary>The element's accessible description matches the expression.</summary>
    public Task ToHaveAccessibleDescriptionAsync(Regex expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyText($"toHaveAccessibleDescription({expected})", timeout, Described(d => d.Description), expected.IsMatch, cancellationToken);

    /// <summary>The message that aria-errormessage points to equals the text. An element that is not invalid has none.</summary>
    public Task ToHaveAccessibleErrorMessageAsync(string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyText($"toHaveAccessibleErrorMessage(\"{expected}\")", timeout, ErrorMessage, actual => actual == expected, cancellationToken);

    /// <summary>The message that aria-errormessage points to matches the expression.</summary>
    public Task ToHaveAccessibleErrorMessageAsync(Regex expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        VerifyText($"toHaveAccessibleErrorMessage({expected})", timeout, ErrorMessage, expected.IsMatch, cancellationToken);

    /// <summary>
    /// The ARIA snapshot of the element matches the template, in the format of <see cref="Locator.AriaSnapshotAsync(double?, System.Threading.CancellationToken)"/>.
    /// The template may leave out nodes, and its names may be <c>/regex/</c>.
    /// </summary>
    public Task ToMatchAriaSnapshotAsync(string template, double? timeout = null, CancellationToken cancellationToken = default)
    {
        var expected = Internal.AriaSnapshot.Parse(template);
        return Verify($"toMatchAriaSnapshot({template.Replace('\n', ' ')})", timeout, async ct =>
        {
            var actual = await _locator.AriaTreeOrNullAsync(ct).ConfigureAwait(false);
            if (actual is null)
            {
                return (null, "element not found");
            }

            return (Internal.AriaSnapshot.Matches(expected, actual), Internal.AriaSnapshot.Format(actual));
        }, cancellationToken);
    }

    // Reads a value the browser computes for the element, from its accessibility description.
    private static Func<ElementHandle, CancellationToken, Task<string?>> Described(Func<(string? Role, string? Name, string? Description), string?> pick) =>
        async (el, ct) => pick(await AccessibilityInspector.DescribeElementAsync(el.Scope.Session, el.ObjectId, ct).ConfigureAwait(false));

    private static Task<string?> ErrorMessage(ElementHandle el, CancellationToken ct) =>
        el.CallValueAsync<string>("function(){ return window.__webwright.errorMessage(this); }", ct);

    // Reads one text of the single matching element and tests it; a missing element never satisfies the assertion.
    private Task VerifyText(
        string assertion,
        double? timeout,
        Func<ElementHandle, CancellationToken, Task<string?>> read,
        Func<string, bool> matches,
        CancellationToken cancellationToken) =>
        Verify(assertion, timeout, async ct =>
        {
            var (found, value) = await _locator.ReadAsync(read, ct).ConfigureAwait(false);
            if (!found)
            {
                return (null, "element not found");
            }

            var actual = value ?? string.Empty;
            return (matches(actual), $"\"{actual}\"");
        }, cancellationToken);

    private const string CssFunction = "function(n){ return getComputedStyle(this).getPropertyValue(n); }";

    /// <summary>Reads one value from the single matching element and tests it.</summary>
    private Task VerifyElement<T>(
        string assertion, double? timeout, CancellationToken cancellationToken, string function, Func<T?, bool> matches, params object?[] arguments) =>
        Verify(assertion, timeout, async ct =>
        {
            var (found, value) = await _locator.ReadAsync(
                (el, token) => el.CallValueAsync<T>(function, token, arguments), ct).ConfigureAwait(false);
            return found ? (matches(value), JsonSerializer.Serialize(value)) : (null, "element not found");
        }, cancellationToken);

    private Task VerifyTexts(string assertion, double? timeout, Func<IReadOnlyList<string>, bool> matches, CancellationToken cancellationToken) =>
        Verify(assertion, timeout, async ct =>
        {
            var texts = await _locator.NormalizedTextsAsync(ct).ConfigureAwait(false);
            return (matches(texts), DescribeList(texts));
        }, cancellationToken);

    private static bool ContainsInOrder<T>(IReadOnlyList<string> actual, IReadOnlyList<T> wanted, Func<string, T, bool> matches)
    {
        var next = 0;
        foreach (var text in actual)
        {
            if (next < wanted.Count && matches(text, wanted[next]))
            {
                next++;
            }
        }

        return next == wanted.Count;
    }

    private static string DescribeList(IEnumerable<string> values) => "[" + string.Join(", ", values.Select(v => $"\"{v}\"")) + "]";

    private Task ToHaveTextAsync(string description, double? timeout, Func<string, bool> matches, string expectedText, CancellationToken cancellationToken) =>
        Verify($"toHaveText({expectedText})", timeout, async ct =>
        {
            var (found, text) = await _locator.ReadAsync(
                (el, token) => el.CallValueAsync<string>(NormalizedTextFunction, token), ct).ConfigureAwait(false);
            if (!found)
            {
                return (null, "element not found");
            }

            var actual = text ?? string.Empty;
            return (matches(actual), $"\"{actual}\"");
        }, cancellationToken);

    private Task ToContainTextInternalAsync(double? timeout, Func<string, bool> matches, string expectedText, string assertion, CancellationToken cancellationToken) =>
        Verify($"{assertion}({expectedText})", timeout, async ct =>
        {
            var (found, text) = await _locator.ReadAsync(
                (el, token) => el.CallValueAsync<string>(NormalizedTextFunction, token), ct).ConfigureAwait(false);
            if (!found)
            {
                return (null, "element not found");
            }

            var actual = text ?? string.Empty;
            return (matches(actual), $"\"{actual}\"");
        }, cancellationToken);

    private const string NormalizedTextFunction = "function(){ return window.__webwright.text(this); }";

    private async Task Verify(
        string assertion, double? timeout, Func<CancellationToken, Task<(bool? Matched, string Actual)>> probe, CancellationToken cancellationToken)
    {
        if (_locator.Page.Context.Tracing.Session is not { } trace)
        {
            await Assertions.VerifyAsync(Name(assertion), timeout, probe, _negated, _soft, cancellationToken, _locator.Page).ConfigureAwait(false);
            return;
        }

        var parenthesis = assertion.IndexOf('(');
        var name = assertion[..parenthesis];
        var entry = trace.Begin(_locator.Page, "expect " + (_negated ? "not." : string.Empty) + name, _locator.ToString(), null);
        try
        {
            await Assertions.VerifyAsync(Name(assertion), timeout, probe, _negated, cancellationToken, _locator.Page).ConfigureAwait(false);
        }
        catch (AssertionException ex)
        {
            entry.Error = await MayBeSecretAsync(name).ConfigureAwait(false)
                ? $"{name} failed (details withheld for a password field)"
                : ex.Message;
            if (_soft is null)
            {
                throw;
            }

            _soft.Record(ex);
        }
        catch (Exception ex)
        {
            entry.Error = ex.Message;
            throw;
        }
        finally
        {
            // The expected value of a password assertion is as secret as the field.
            if (!await MayBeSecretAsync(name).ConfigureAwait(false))
            {
                entry.Value = assertion[(parenthesis + 1)..^1] is { Length: > 0 } expected ? expected : null;
            }

            await trace.EndAsync(_locator.Page, entry).ConfigureAwait(false);
        }
    }

    // Only assertions that read a field's content can reveal it; when in doubt, say it may.
    private async Task<bool> MayBeSecretAsync(string assertion)
    {
        if (assertion is not ("toHaveValue" or "toHaveValues" or "toHaveAttribute" or "toHaveJSProperty"))
        {
            return false;
        }

        try
        {
            var (found, secret) = await _locator.ReadAsync(
                (el, token) => el.CallValueAsync<bool>("function(){ return window.__webwright.isSecret(this); }", token), CancellationToken.None).ConfigureAwait(false);
            return !found || secret;
        }
        catch (WebwrightException)
        {
            return true;
        }
    }
}

/// <summary>Assertions about a <see cref="Page"/>.</summary>
public sealed partial class PageAssertions
{
    private readonly Page _page;
    private readonly bool _negated;
    private readonly SoftAssertions? _soft;

    internal PageAssertions(Page page, bool negated, SoftAssertions? soft)
    {
        _page = page;
        _negated = negated;
        _soft = soft;
    }

    /// <summary>The same assertions, expecting the opposite.</summary>
    public PageAssertions Not => new(_page, !_negated, _soft);

    /// <summary>The page's aria snapshot, taken from the html element, matches the template.</summary>
    public Task ToMatchAriaSnapshotAsync(string template, double? timeout = null, CancellationToken cancellationToken = default)
    {
        var expected = Internal.AriaSnapshot.Parse(template);
        return Verify($"toMatchAriaSnapshot({template.Replace('\n', ' ')})", timeout, async ct =>
        {
            var actual = await _page.Locator("html").AriaTreeOrNullAsync(ct).ConfigureAwait(false);
            if (actual is null)
            {
                return (null, "element not found");
            }

            return (Internal.AriaSnapshot.Matches(expected, actual), Internal.AriaSnapshot.Format(actual));
        }, cancellationToken);
    }

    /// <summary>The title of the document equals or matches.</summary>
    public Task ToHaveTitleAsync(string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify($"toHaveTitle(\"{expected}\")", timeout, async ct =>
        {
            var title = await _page.TitleAsync(ct).ConfigureAwait(false);
            return (title == expected, $"\"{title}\"");
        }, cancellationToken);

    /// <summary>The title of the document equals or matches.</summary>
    public Task ToHaveTitleAsync(Regex expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify($"toHaveTitle({expected})", timeout, async ct =>
        {
            var title = await _page.TitleAsync(ct).ConfigureAwait(false);
            return (expected.IsMatch(title), $"\"{title}\"");
        }, cancellationToken);

    /// <summary>The URL of the page equals or matches.</summary>
    public Task ToHaveURLAsync(string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify($"toHaveURL(\"{expected}\")", timeout, _ => Task.FromResult<(bool?, string)>((_page.Url == _page.Context.ResolveUrl(expected), _page.Url)), cancellationToken);

    /// <summary>The URL of the page equals or matches.</summary>
    public Task ToHaveURLAsync(Regex expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify($"toHaveURL({expected})", timeout, _ => Task.FromResult<(bool?, string)>((expected.IsMatch(_page.Url), _page.Url)), cancellationToken);

    private Task Verify(
        string assertion, double? timeout, Func<CancellationToken, Task<(bool? Matched, string Actual)>> probe, CancellationToken cancellationToken) =>
        Traced.RunAsync(
            _page,
            "expect " + (_negated ? "not." : string.Empty) + assertion,
            "page",
            null,
            () => Assertions.VerifyAsync($"expect(page).{(_negated ? "not." : string.Empty)}{assertion}", timeout, probe, _negated, _soft, cancellationToken, _page));
}
