using System.Text.RegularExpressions;

namespace TNagy.Webwright;

/// <summary>
/// Overloads of the assertions that take an <see cref="AssertionOptions"/> in place of the timeout. Each calls the
/// overload with the timeout, so the two forms behave the same.
/// </summary>
public sealed partial class LocatorAssertions
{
    /// <summary>Same as <see cref="ToBeVisibleAsync(double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToBeVisibleAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeVisibleAsync(options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToBeHiddenAsync(double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToBeHiddenAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeHiddenAsync(options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToBeAttachedAsync(double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToBeAttachedAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeAttachedAsync(options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToBeEnabledAsync(double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToBeEnabledAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeEnabledAsync(options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToBeDisabledAsync(double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToBeDisabledAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeDisabledAsync(options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToBeEditableAsync(double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToBeEditableAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeEditableAsync(options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToBeCheckedAsync(double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToBeCheckedAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeCheckedAsync(options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveTextAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveTextAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveTextAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveTextAsync(Regex, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveTextAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveTextAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToContainTextAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToContainTextAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToContainTextAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToContainTextAsync(Regex, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToContainTextAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToContainTextAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveValueAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveValueAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveValueAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveValueAsync(Regex, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveValueAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveValueAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveAttributeAsync(string, string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="name">The name to check.</param>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveAttributeAsync(string name, string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAttributeAsync(name, expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveAttributeAsync(string, Regex, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="name">The name to check.</param>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveAttributeAsync(string name, Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAttributeAsync(name, expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveValuesAsync(IEnumerable{string}, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveValuesAsync(IEnumerable<string> expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveValuesAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveCountAsync(int, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveCountAsync(int expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveCountAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveClassAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expectedClass">The class names to match.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveClassAsync(string expectedClass, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveClassAsync(expectedClass, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToContainClassAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expectedClass">The class name the element must have.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToContainClassAsync(string expectedClass, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToContainClassAsync(expectedClass, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToContainClassAsync(IEnumerable{string}, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expectedClasses">The class names the element must have.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToContainClassAsync(IEnumerable<string> expectedClasses, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToContainClassAsync(expectedClasses, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveTextAsync(IEnumerable{string}, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveTextAsync(IEnumerable<string> expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveTextAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveTextAsync(IEnumerable{Regex}, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveTextAsync(IEnumerable<Regex> expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveTextAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToContainTextAsync(IEnumerable{string}, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToContainTextAsync(IEnumerable<string> expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToContainTextAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToContainTextAsync(IEnumerable{Regex}, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToContainTextAsync(IEnumerable<Regex> expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToContainTextAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveIdAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveIdAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveIdAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveIdAsync(Regex, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveIdAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveIdAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveCSSAsync(string, string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="name">The name to check.</param>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveCSSAsync(string name, string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveCSSAsync(name, expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveCSSAsync(string, Regex, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="name">The name to check.</param>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveCSSAsync(string name, Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveCSSAsync(name, expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveJSPropertyAsync(string, object?, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="name">The name to check.</param>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveJSPropertyAsync(string name, object? expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveJSPropertyAsync(name, expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToBeFocusedAsync(double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToBeFocusedAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeFocusedAsync(options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToBeEmptyAsync(double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToBeEmptyAsync(AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToBeEmptyAsync(options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToBeInViewportAsync(double?, double, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="ratio">The fraction of the element that must be in the viewport, from 0 to 1.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToBeInViewportAsync(AssertionOptions? options, double ratio = 0, CancellationToken cancellationToken = default) =>
        ToBeInViewportAsync(options?.Timeout, ratio, cancellationToken);

    /// <summary>Same as <see cref="ToHaveRoleAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveRoleAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveRoleAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveAccessibleNameAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveAccessibleNameAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAccessibleNameAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveAccessibleNameAsync(Regex, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveAccessibleNameAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAccessibleNameAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveAccessibleDescriptionAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveAccessibleDescriptionAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAccessibleDescriptionAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveAccessibleDescriptionAsync(Regex, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveAccessibleDescriptionAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAccessibleDescriptionAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveAccessibleErrorMessageAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveAccessibleErrorMessageAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAccessibleErrorMessageAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveAccessibleErrorMessageAsync(Regex, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveAccessibleErrorMessageAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveAccessibleErrorMessageAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToMatchAriaSnapshotAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="template">The ARIA snapshot template to match.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToMatchAriaSnapshotAsync(string template, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToMatchAriaSnapshotAsync(template, options?.Timeout, cancellationToken);

}
/// <summary>
/// Overloads of the page assertions that take an <see cref="AssertionOptions"/> in place of the timeout.
/// </summary>
public sealed partial class PageAssertions
{
    /// <summary>Same as <see cref="ToHaveTitleAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveTitleAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveTitleAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveTitleAsync(Regex, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveTitleAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveTitleAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveURLAsync(string, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveURLAsync(string expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveURLAsync(expected, options?.Timeout, cancellationToken);

    /// <summary>Same as <see cref="ToHaveURLAsync(Regex, double?, CancellationToken)"/>, with the timeout taken from the options.</summary>
    /// <param name="expected">The value to compare with.</param>
    /// <param name="options">The timeout to use. Null uses <see cref="Assertions.DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task ToHaveURLAsync(Regex expected, AssertionOptions? options, CancellationToken cancellationToken = default) =>
        ToHaveURLAsync(expected, options?.Timeout, cancellationToken);

}
