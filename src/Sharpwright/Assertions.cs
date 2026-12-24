using System.Text.RegularExpressions;
using Sharpwright.Internal;

namespace Sharpwright;

/// <summary>Thrown when an assertion does not hold before its timeout.</summary>
public sealed class AssertionException : SharpwrightException
{
    public AssertionException(string message) : base(message) { }
}

/// <summary>Entry point for web-first assertions that retry until they pass. Mirrors Playwright's <c>expect</c>.</summary>
public static class Assertions
{
    /// <summary>Default timeout in milliseconds for assertions (Playwright's default is 5 seconds).</summary>
    public static double DefaultTimeout { get; set; } = 5_000;

    public static LocatorAssertions Expect(Locator locator)
    {
        ArgumentNullException.ThrowIfNull(locator);
        return new LocatorAssertions(locator, negated: false);
    }

    public static PageAssertions Expect(Page page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return new PageAssertions(page, negated: false);
    }

    /// <summary>Retries <paramref name="probe"/> until it reports a match whose polarity equals the expectation.</summary>
    internal static async Task VerifyAsync(
        string description,
        double? timeout,
        Func<CancellationToken, Task<(bool? Matched, string Actual)>> probe,
        bool negated)
    {
        var ms = timeout ?? DefaultTimeout;
        await Waiter.PollAsync<bool>(async ct =>
        {
            var (matched, actual) = await probe(ct).ConfigureAwait(false);
            // Matched == null means the element was not found, which never satisfies an assertion (even a negated one).
            var pass = matched.HasValue && matched.Value != negated;
            return pass
                ? Attempt<bool>.Done(true)
                : Attempt<bool>.Pending(actual);
        }, ms, description, onTimeout: message => new AssertionException($"{description} failed\n{message}"))
            .ConfigureAwait(false);
    }

    internal static string Normalize(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
}

/// <summary>Assertions about a <see cref="Locator"/>.</summary>
public sealed class LocatorAssertions
{
    private readonly Locator _locator;
    private readonly bool _negated;

    internal LocatorAssertions(Locator locator, bool negated)
    {
        _locator = locator;
        _negated = negated;
    }

    /// <summary>Inverts the next assertion.</summary>
    public LocatorAssertions Not => new(_locator, !_negated);

    private string Name(string assertion) => $"expect({_locator}).{(_negated ? "not." : string.Empty)}{assertion}";

    public Task ToBeVisibleAsync(double? timeout = null) =>
        Verify("toBeVisible()", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            return (state?.Visible ?? false, state is null ? "element not found" : state.Visible ? "visible" : "not visible");
        });

    public Task ToBeHiddenAsync(double? timeout = null) =>
        Verify("toBeHidden()", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            return (state is null || !state.Visible, state is null ? "element not found" : state.Visible ? "visible" : "hidden");
        });

    public Task ToBeAttachedAsync(double? timeout = null) =>
        Verify("toBeAttached()", timeout, async ct =>
        {
            var count = await _locator.CountAsync(ct).ConfigureAwait(false);
            return (count == 1, count == 0 ? "not attached" : $"attached ({count})");
        });

    public Task ToBeEnabledAsync(double? timeout = null) =>
        Verify("toBeEnabled()", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            return (state is null ? null : state.Enabled, state is null ? "element not found" : state.Enabled ? "enabled" : "disabled");
        });

    public Task ToBeDisabledAsync(double? timeout = null) =>
        Verify("toBeDisabled()", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            return (state is null ? null : !state.Enabled, state is null ? "element not found" : state.Enabled ? "enabled" : "disabled");
        });

    public Task ToBeEditableAsync(double? timeout = null) =>
        Verify("toBeEditable()", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            return (state is null ? null : state.Editable, state is null ? "element not found" : state.Editable ? "editable" : "not editable");
        });

    public Task ToBeCheckedAsync(double? timeout = null) =>
        Verify("toBeChecked()", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            return (state is null ? null : state.Checked, state is null ? "element not found" : state.Checked ? "checked" : "not checked");
        });

    public Task ToHaveTextAsync(string expected, double? timeout = null) =>
        ToHaveTextAsync(Assertions.Normalize(expected), timeout, actual => actual == Assertions.Normalize(expected), $"\"{expected}\"");

    public Task ToHaveTextAsync(Regex expected, double? timeout = null) =>
        ToHaveTextAsync(expected.ToString(), timeout, actual => expected.IsMatch(actual), expected.ToString());

    public Task ToContainTextAsync(string expected, double? timeout = null) =>
        ToContainTextInternalAsync(timeout, actual => actual.Contains(Assertions.Normalize(expected), StringComparison.Ordinal), $"\"{expected}\"", "toContainText");

    public Task ToContainTextAsync(Regex expected, double? timeout = null) =>
        ToContainTextInternalAsync(timeout, actual => expected.IsMatch(actual), expected.ToString(), "toContainText");

    public Task ToHaveValueAsync(string expected, double? timeout = null) =>
        Verify($"toHaveValue(\"{expected}\")", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            if (state is null)
            {
                return (null, "element not found");
            }

            return (state.Value == expected, $"\"{state.Value}\"");
        });

    public Task ToHaveValueAsync(Regex expected, double? timeout = null) =>
        Verify($"toHaveValue({expected})", timeout, async ct =>
        {
            var state = await _locator.InspectOrNullAsync(ct).ConfigureAwait(false);
            if (state is null)
            {
                return (null, "element not found");
            }

            return (expected.IsMatch(state.Value ?? string.Empty), $"\"{state.Value}\"");
        });

    public Task ToHaveAttributeAsync(string name, string expected, double? timeout = null) =>
        Verify($"toHaveAttribute(\"{name}\", \"{expected}\")", timeout, async ct =>
        {
            var (found, actual) = await _locator.ReadAsync(
                (el, token) => el.CallValueAsync<string>("function(n){ return this.getAttribute(n); }", token, name), ct).ConfigureAwait(false);
            if (!found)
            {
                return (null, "element not found");
            }

            return (actual == expected, actual is null ? "attribute missing" : $"\"{actual}\"");
        });

    public Task ToHaveCountAsync(int expected, double? timeout = null) =>
        Verify($"toHaveCount({expected})", timeout, async ct =>
        {
            var count = await _locator.CountAsync(ct).ConfigureAwait(false);
            return (count == expected, count.ToString());
        });

    public Task ToHaveClassAsync(string expectedClass, double? timeout = null) =>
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
        });

    private Task ToHaveTextAsync(string description, double? timeout, Func<string, bool> matches, string expectedText) =>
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
        });

    private Task ToContainTextInternalAsync(double? timeout, Func<string, bool> matches, string expectedText, string assertion) =>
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
        });

    private const string NormalizedTextFunction = "function(){ return (this.textContent || '').replace(/\\s+/g, ' ').trim(); }";

    private Task Verify(string assertion, double? timeout, Func<CancellationToken, Task<(bool? Matched, string Actual)>> probe) =>
        Assertions.VerifyAsync(Name(assertion), timeout, probe, _negated);
}

/// <summary>Assertions about a <see cref="Page"/>.</summary>
public sealed class PageAssertions
{
    private readonly Page _page;
    private readonly bool _negated;

    internal PageAssertions(Page page, bool negated)
    {
        _page = page;
        _negated = negated;
    }

    public PageAssertions Not => new(_page, !_negated);

    public Task ToHaveTitleAsync(string expected, double? timeout = null) =>
        Verify($"toHaveTitle(\"{expected}\")", timeout, async ct =>
        {
            var title = await _page.TitleAsync(ct).ConfigureAwait(false);
            return (title == expected, $"\"{title}\"");
        });

    public Task ToHaveTitleAsync(Regex expected, double? timeout = null) =>
        Verify($"toHaveTitle({expected})", timeout, async ct =>
        {
            var title = await _page.TitleAsync(ct).ConfigureAwait(false);
            return (expected.IsMatch(title), $"\"{title}\"");
        });

    public Task ToHaveURLAsync(string expected, double? timeout = null) =>
        Verify($"toHaveURL(\"{expected}\")", timeout, _ => Task.FromResult<(bool?, string)>((_page.Url == expected, _page.Url)));

    public Task ToHaveURLAsync(Regex expected, double? timeout = null) =>
        Verify($"toHaveURL({expected})", timeout, _ => Task.FromResult<(bool?, string)>((expected.IsMatch(_page.Url), _page.Url)));

    private Task Verify(string assertion, double? timeout, Func<CancellationToken, Task<(bool? Matched, string Actual)>> probe) =>
        Assertions.VerifyAsync($"expect(page).{(_negated ? "not." : string.Empty)}{assertion}", timeout, probe, _negated);
}
