using System.Text.Json;

namespace TNagy.Webwright;

// Playwright-style overloads: an AriaRole instead of a role string, options instead of a bool, and a non-generic
// EvaluateAsync that returns the JSON value.
public sealed partial class Frame
{
    /// <summary>Elements by their ARIA role.</summary>
    public Locator GetByRole(AriaRole role, GetByRoleOptions? options = null) => GetByRole(role.ToRoleName(), options);

    /// <summary>Elements by their label, with options.</summary>
    public Locator GetByLabel(string text, GetByLabelOptions options) => GetByLabel(text, options.Exact);

    /// <summary>Evaluates a JavaScript expression in this frame and returns its JSON value.</summary>
    public Task<JsonElement?> EvaluateAsync(string expression, CancellationToken cancellationToken = default) =>
        EvaluateAsync<JsonElement?>(expression, cancellationToken);

    /// <summary>Evaluates a JavaScript function with an argument in this frame and returns its JSON value.</summary>
    public Task<JsonElement?> EvaluateAsync(string expression, object? arg, CancellationToken cancellationToken = default) =>
        EvaluateAsync<JsonElement?>(expression, arg, cancellationToken);
}
