namespace TNagy.Webwright;

// Implementations of ILocator whose results are typed as interfaces.
public sealed partial class Locator
{
    IPage ILocator.Page => Page;

    ILocator ILocator.Locate(string selector) => Locate(selector);

    ILocator ILocator.GetByText(string text, bool exact) => GetByText(text, exact);

    ILocator ILocator.GetByRole(string role, GetByRoleOptions? options) => GetByRole(role, options);

    ILocator ILocator.GetByLabel(string text, bool exact) => GetByLabel(text, exact);

    ILocator ILocator.GetByPlaceholder(string text, bool exact) => GetByPlaceholder(text, exact);

    ILocator ILocator.GetByTestId(string testId) => GetByTestId(testId);

    ILocator ILocator.GetByTitle(string text, bool exact) => GetByTitle(text, exact);

    ILocator ILocator.First => First;

    ILocator ILocator.Last => Last;

    ILocator ILocator.Nth(int index) => Nth(index);

    ILocator ILocator.Filter(FilterOptions options) => Filter(options);

    async Task<IReadOnlyList<ILocator>> ILocator.AllAsync(CancellationToken cancellationToken) =>
        await AllAsync(cancellationToken).ConfigureAwait(false);

    ILocator ILocator.Locator(string selector) => Locate(selector);

    ILocator ILocator.GetByRole(AriaRole role, GetByRoleOptions? options) => GetByRole(role, options);

    ILocator ILocator.GetByLabel(string text, GetByLabelOptions options) => GetByLabel(text, options);

    Task<IReadOnlyList<string>> ILocator.SelectOptionAsync(SelectOptionValue option, ActionOptions? options, CancellationToken cancellationToken) =>
        SelectOptionAsync(option, options, cancellationToken);

    Task<System.Text.Json.JsonElement?> ILocator.EvaluateAsync(string functionDeclaration, CancellationToken cancellationToken) =>
        EvaluateAsync(functionDeclaration, cancellationToken);

    Task<System.Text.Json.JsonElement?> ILocator.EvaluateAsync(string functionDeclaration, object? arg, double? timeout, CancellationToken cancellationToken) =>
        EvaluateAsync(functionDeclaration, arg, timeout, cancellationToken);
}
