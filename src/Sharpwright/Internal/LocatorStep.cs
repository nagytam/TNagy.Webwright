namespace Sharpwright.Internal;

/// <summary>
/// One step of a locator chain. The browser-side engine applies steps in order; each step narrows or
/// expands the current set of elements.
/// </summary>
internal sealed record LocatorStep(
    string Kind,
    string? Value = null,
    string? Role = null,
    string? Name = null,
    bool Exact = false,
    int Index = 0,
    string? HasText = null)
{
    /// <summary>Parses a selector string. Supports css (default), css=, xpath=, //xpath, and text=.</summary>
    public static LocatorStep ParseSelector(string selector)
    {
        if (string.IsNullOrWhiteSpace(selector))
        {
            throw new ArgumentException("A selector must not be empty.", nameof(selector));
        }

        if (selector.StartsWith("xpath=", StringComparison.Ordinal))
        {
            return new LocatorStep("xpath", selector["xpath=".Length..]);
        }

        if (selector.StartsWith("//", StringComparison.Ordinal) || selector.StartsWith("(//", StringComparison.Ordinal))
        {
            return new LocatorStep("xpath", selector);
        }

        if (selector.StartsWith("text=", StringComparison.Ordinal))
        {
            var text = selector["text=".Length..];
            if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
            {
                return new LocatorStep("text", text[1..^1], Exact: true);
            }

            return new LocatorStep("text", text);
        }

        return new LocatorStep("css", selector.StartsWith("css=", StringComparison.Ordinal) ? selector["css=".Length..] : selector);
    }

    /// <summary>Human-readable form used in error messages.</summary>
    public string Describe() => Kind switch
    {
        "role" => Name is null ? $"getByRole(\"{Role}\")" : $"getByRole(\"{Role}\", name: \"{Name}\")",
        "nth" => Index < 0 ? "last()" : $"nth({Index})",
        "filter" => $"filter(hasText: \"{HasText}\")",
        "css" => $"css={Value}",
        "xpath" => $"xpath={Value}",
        "text" => $"text=\"{Value}\"",
        _ => $"{Kind}(\"{Value}\")",
    };
}
