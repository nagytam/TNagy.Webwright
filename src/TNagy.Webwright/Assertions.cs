using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Thrown when an assertion does not hold before its timeout.</summary>
public sealed class AssertionException : WebwrightException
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
        return new LocatorAssertions(locator, negated: false, soft: null);
    }

    public static PageAssertions Expect(Page page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return new PageAssertions(page, negated: false, soft: null);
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
        }, ms, description, onTimeout: message => new AssertionException($"{description} failed\n{message}"))
            .ConfigureAwait(false);
    }

    /// <summary>Verifies, recording a failure in <paramref name="soft"/> instead of throwing when one is given.</summary>
    internal static async Task VerifyAsync(
        string description,
        double? timeout,
        Func<CancellationToken, Task<(bool? Matched, string Actual)>> probe,
        bool negated,
        SoftAssertions? soft)
    {
        try
        {
            await VerifyAsync(description, timeout, probe, negated).ConfigureAwait(false);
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

    public LocatorAssertions Expect(Locator locator)
    {
        ArgumentNullException.ThrowIfNull(locator);
        return new LocatorAssertions(locator, negated: false, this);
    }

    public PageAssertions Expect(Page page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return new PageAssertions(page, negated: false, this);
    }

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
public sealed class LocatorAssertions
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

    /// <summary>The locator matches exactly these many elements, with these texts in order.</summary>
    public Task ToHaveTextAsync(IEnumerable<string> expected, double? timeout = null)
    {
        var wanted = expected.Select(Assertions.Normalize).ToArray();
        return VerifyTexts($"toHaveText({DescribeList(wanted)})", timeout, actual => actual.SequenceEqual(wanted, StringComparer.Ordinal));
    }

    public Task ToHaveTextAsync(IEnumerable<Regex> expected, double? timeout = null)
    {
        var wanted = expected.ToArray();
        return VerifyTexts(
            $"toHaveText([{string.Join(", ", wanted.Select(r => r.ToString()))}])",
            timeout,
            actual => actual.Count == wanted.Length && actual.Zip(wanted).All(pair => pair.Second.IsMatch(pair.First)));
    }

    /// <summary>Each expected text is contained in a different matching element, in the same order.</summary>
    public Task ToContainTextAsync(IEnumerable<string> expected, double? timeout = null)
    {
        var wanted = expected.Select(Assertions.Normalize).ToArray();
        return VerifyTexts(
            $"toContainText({DescribeList(wanted)})",
            timeout,
            actual => ContainsInOrder(actual, wanted, (text, part) => text.Contains(part, StringComparison.Ordinal)));
    }

    public Task ToContainTextAsync(IEnumerable<Regex> expected, double? timeout = null)
    {
        var wanted = expected.ToArray();
        return VerifyTexts(
            $"toContainText([{string.Join(", ", wanted.Select(r => r.ToString()))}])",
            timeout,
            actual => ContainsInOrder(actual, wanted, (text, pattern) => pattern.IsMatch(text)));
    }

    public Task ToHaveIdAsync(string expected, double? timeout = null) =>
        VerifyElement($"toHaveId(\"{expected}\")", timeout, "function(){ return this.getAttribute('id') || ''; }", (string? id) => id == expected);

    public Task ToHaveIdAsync(Regex expected, double? timeout = null) =>
        VerifyElement($"toHaveId({expected})", timeout, "function(){ return this.getAttribute('id') || ''; }", (string? id) => expected.IsMatch(id ?? string.Empty));

    /// <summary>The computed value of a CSS property, e.g. ("color", "rgb(255, 0, 0)").</summary>
    public Task ToHaveCSSAsync(string name, string expected, double? timeout = null) =>
        VerifyElement($"toHaveCSS(\"{name}\", \"{expected}\")", timeout, CssFunction, (string? value) => value == expected, name);

    public Task ToHaveCSSAsync(string name, Regex expected, double? timeout = null) =>
        VerifyElement($"toHaveCSS(\"{name}\", {expected})", timeout, CssFunction, (string? value) => expected.IsMatch(value ?? string.Empty), name);

    /// <summary>A JavaScript property of the element equals <paramref name="expected"/>, compared as JSON.</summary>
    public Task ToHaveJSPropertyAsync(string name, object? expected, double? timeout = null)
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
        });
    }

    /// <summary>The element is the focused one in its document or shadow root.</summary>
    public Task ToBeFocusedAsync(double? timeout = null) =>
        VerifyElement("toBeFocused()", timeout, "function(){ return window.__webwright.isFocused(this); }", (bool focused) => focused);

    /// <summary>An input with no value, or an element with no text.</summary>
    public Task ToBeEmptyAsync(double? timeout = null) =>
        VerifyElement("toBeEmpty()", timeout, "function(){ return window.__webwright.isEmpty(this); }", (bool empty) => empty);

    /// <summary>The element intersects the viewport; with <paramref name="ratio"/> above zero, at least that fraction of it does.</summary>
    public Task ToBeInViewportAsync(double? timeout = null, double ratio = 0) =>
        VerifyElement(
            ratio > 0 ? $"toBeInViewport(ratio: {ratio})" : "toBeInViewport()",
            timeout,
            "function(){ return window.__webwright.viewportRatio(this); }",
            (double visible) => visible > 0 && visible >= ratio - 1e-6);

    private const string CssFunction = "function(n){ return getComputedStyle(this).getPropertyValue(n); }";

    /// <summary>Reads one value from the single matching element and tests it.</summary>
    private Task VerifyElement<T>(string assertion, double? timeout, string function, Func<T?, bool> matches, params object?[] arguments) =>
        Verify(assertion, timeout, async ct =>
        {
            var (found, value) = await _locator.ReadAsync(
                (el, token) => el.CallValueAsync<T>(function, token, arguments), ct).ConfigureAwait(false);
            return found ? (matches(value), JsonSerializer.Serialize(value)) : (null, "element not found");
        });

    private Task VerifyTexts(string assertion, double? timeout, Func<IReadOnlyList<string>, bool> matches) =>
        Verify(assertion, timeout, async ct =>
        {
            var texts = await _locator.NormalizedTextsAsync(ct).ConfigureAwait(false);
            return (matches(texts), DescribeList(texts));
        });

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

    private const string NormalizedTextFunction = "function(){ return window.__webwright.text(this); }";

    private Task Verify(string assertion, double? timeout, Func<CancellationToken, Task<(bool? Matched, string Actual)>> probe) =>
        TracedVerifyAsync(assertion, timeout, probe);

    private async Task TracedVerifyAsync(string assertion, double? timeout, Func<CancellationToken, Task<(bool? Matched, string Actual)>> probe)
    {
        if (_locator.Page.Context.Tracing.Session is not { } trace)
        {
            await Assertions.VerifyAsync(Name(assertion), timeout, probe, _negated, _soft).ConfigureAwait(false);
            return;
        }

        var parenthesis = assertion.IndexOf('(');
        var name = assertion[..parenthesis];
        var entry = trace.Begin(_locator.Page, "expect " + (_negated ? "not." : string.Empty) + name, _locator.ToString(), null);
        try
        {
            await Assertions.VerifyAsync(Name(assertion), timeout, probe, _negated).ConfigureAwait(false);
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
public sealed class PageAssertions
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

    public PageAssertions Not => new(_page, !_negated, _soft);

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
        Verify($"toHaveURL(\"{expected}\")", timeout, _ => Task.FromResult<(bool?, string)>((_page.Url == _page.Context.ResolveUrl(expected), _page.Url)));

    public Task ToHaveURLAsync(Regex expected, double? timeout = null) =>
        Verify($"toHaveURL({expected})", timeout, _ => Task.FromResult<(bool?, string)>((expected.IsMatch(_page.Url), _page.Url)));

    private Task Verify(string assertion, double? timeout, Func<CancellationToken, Task<(bool? Matched, string Actual)>> probe) =>
        Traced.RunAsync(
            _page,
            "expect " + (_negated ? "not." : string.Empty) + assertion,
            "page",
            null,
            () => Assertions.VerifyAsync($"expect(page).{(_negated ? "not." : string.Empty)}{assertion}", timeout, probe, _negated, _soft));
}
