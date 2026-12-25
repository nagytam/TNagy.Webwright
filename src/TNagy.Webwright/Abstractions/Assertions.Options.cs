using System.Text.RegularExpressions;

namespace TNagy.Webwright;

// Overloads that take an options object instead of a timeout, so call sites can pass options the same way.
public sealed partial class LocatorAssertions
{
    public Task ToBeVisibleAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeVisibleAsync(options?.Timeout, cancellationToken);

    public Task ToBeHiddenAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeHiddenAsync(options?.Timeout, cancellationToken);

    public Task ToBeAttachedAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeAttachedAsync(options?.Timeout, cancellationToken);

    public Task ToBeEnabledAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeEnabledAsync(options?.Timeout, cancellationToken);

    public Task ToBeDisabledAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeDisabledAsync(options?.Timeout, cancellationToken);

    public Task ToBeEditableAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeEditableAsync(options?.Timeout, cancellationToken);

    public Task ToBeCheckedAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeCheckedAsync(options?.Timeout, cancellationToken);

    public Task ToHaveTextAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveTextAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveTextAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveTextAsync(expected, options?.Timeout, cancellationToken);

    public Task ToContainTextAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToContainTextAsync(expected, options?.Timeout, cancellationToken);

    public Task ToContainTextAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToContainTextAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveValueAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveValueAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveValueAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveValueAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveAttributeAsync(string name, string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAttributeAsync(name, expected, options?.Timeout, cancellationToken);

    public Task ToHaveAttributeAsync(string name, Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAttributeAsync(name, expected, options?.Timeout, cancellationToken);

    public Task ToHaveValuesAsync(IEnumerable<string> expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveValuesAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveCountAsync(int expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveCountAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveClassAsync(string expectedClass, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveClassAsync(expectedClass, options?.Timeout, cancellationToken);

    public Task ToHaveTextAsync(IEnumerable<string> expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveTextAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveTextAsync(IEnumerable<Regex> expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveTextAsync(expected, options?.Timeout, cancellationToken);

    public Task ToContainTextAsync(IEnumerable<string> expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToContainTextAsync(expected, options?.Timeout, cancellationToken);

    public Task ToContainTextAsync(IEnumerable<Regex> expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToContainTextAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveIdAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveIdAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveIdAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveIdAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveCSSAsync(string name, string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveCSSAsync(name, expected, options?.Timeout, cancellationToken);

    public Task ToHaveCSSAsync(string name, Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveCSSAsync(name, expected, options?.Timeout, cancellationToken);

    public Task ToHaveJSPropertyAsync(string name, object? expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveJSPropertyAsync(name, expected, options?.Timeout, cancellationToken);

    public Task ToBeFocusedAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeFocusedAsync(options?.Timeout, cancellationToken);

    public Task ToBeEmptyAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeEmptyAsync(options?.Timeout, cancellationToken);

    public Task ToBeInViewportAsync(AssertionOptions? options, double ratio = 0, CancellationToken cancellationToken = default) =>
        ToBeInViewportAsync(options?.Timeout, ratio, cancellationToken);

    public Task ToHaveRoleAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveRoleAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveAccessibleNameAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAccessibleNameAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveAccessibleNameAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAccessibleNameAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveAccessibleDescriptionAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAccessibleDescriptionAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveAccessibleDescriptionAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAccessibleDescriptionAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveAccessibleErrorMessageAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAccessibleErrorMessageAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveAccessibleErrorMessageAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAccessibleErrorMessageAsync(expected, options?.Timeout, cancellationToken);

    public Task ToMatchAriaSnapshotAsync(string template, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToMatchAriaSnapshotAsync(template, options?.Timeout, cancellationToken);

}
public sealed partial class PageAssertions
{
    public Task ToHaveTitleAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveTitleAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveTitleAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveTitleAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveURLAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveURLAsync(expected, options?.Timeout, cancellationToken);

    public Task ToHaveURLAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveURLAsync(expected, options?.Timeout, cancellationToken);

}
