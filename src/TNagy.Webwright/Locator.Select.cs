using System.Text.Json;

namespace TNagy.Webwright;

// Playwright-style overloads: selecting by SelectOptionValue, and a non-generic EvaluateAsync that returns the JSON value.
public sealed partial class Locator
{
    /// <summary>Selects the option of a select element matching this value, label or index. Returns the selected values.</summary>
    public Task<IReadOnlyList<string>> SelectOptionAsync(SelectOptionValue option, ActionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(option);
        return SelectOptionAsync([option], options, cancellationToken);
    }

    /// <summary>Selects options of a select element, each matching a value, label or index. Returns the selected values.</summary>
    public Task<IReadOnlyList<string>> SelectOptionAsync(SelectOptionValue[] options, ActionOptions? actionOptions = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var wanted = options.Select(o => (object)new { value = o.Value, label = o.Label, index = o.Index }).ToArray();
        return SelectOptionsWithCriteriaAsync(wanted, string.Join(", ", options.Select(o => o.Value ?? o.Label ?? $"#{o.Index}")), actionOptions, cancellationToken);
    }

    /// <summary>Runs a JavaScript function with the element as its argument and returns its JSON value.</summary>
    public Task<JsonElement?> EvaluateAsync(string functionDeclaration, CancellationToken cancellationToken = default) =>
        EvaluateAsync<JsonElement?>(functionDeclaration, cancellationToken);

    /// <summary>Runs a JavaScript function with the element and <paramref name="arg"/> and returns its JSON value.</summary>
    public Task<JsonElement?> EvaluateAsync(string functionDeclaration, object? arg, double? timeout = null, CancellationToken cancellationToken = default) =>
        EvaluateAsync<JsonElement?>(functionDeclaration, arg, timeout, cancellationToken);
}
