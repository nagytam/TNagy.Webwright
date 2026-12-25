using System.Text.RegularExpressions;

namespace TNagy.Webwright.Internal;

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
    /// <summary>Marks where a chain continues in the document of the iframe matched so far. Handled outside the page.</summary>
    public const string ContentFrameKind = "contentframe";

    public static string Serialize(IEnumerable<LocatorStep> steps) => System.Text.Json.JsonSerializer.Serialize(steps, Json.Options);

    /// <summary>Regular expression used instead of <see cref="Value"/> or <see cref="Name"/>.</summary>
    public JsRegex? Pattern { get; init; }

    public bool IncludeHidden { get; init; }

    /// <summary>ARIA states a "role" step requires, as strings: "checked" -> "true", "level" -> "2".</summary>
    public IReadOnlyDictionary<string, string>? States { get; init; }

    /// <summary>The other locator of an "and" or "or" step.</summary>
    public IReadOnlyList<LocatorStep>? Inner { get; init; }

    public IReadOnlyList<LocatorStep>? Has { get; init; }

    public IReadOnlyList<LocatorStep>? HasNot { get; init; }

    public string? HasNotText { get; init; }

    public JsRegex? HasTextPattern { get; init; }

    public JsRegex? HasNotTextPattern { get; init; }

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
        "role" => Name is null && Pattern is null ? $"getByRole(\"{Role}\")" : $"getByRole(\"{Role}\", name: {Pattern?.ToString() ?? $"\"{Name}\""})",
        ContentFrameKind => "contentFrame",
        "nth" => Index < 0 ? "last()" : $"nth({Index})",
        "filter" => DescribeFilter(),
        "and" or "or" => $"{Kind}({Describe(Inner!)})",
        "css" => $"css={Value}",
        "xpath" => $"xpath={Value}",
        "text" => Pattern is null ? $"text=\"{Value}\"" : $"text={Pattern}",
        _ => Pattern is null ? $"{Kind}(\"{Value}\")" : $"{Kind}({Pattern})",
    };

    public static string Describe(IEnumerable<LocatorStep> steps) => string.Join(" >> ", steps.Select(s => s.Describe()));

    private string DescribeFilter()
    {
        var parts = new List<string>();
        if (HasText is not null || HasTextPattern is not null)
        {
            parts.Add($"hasText: {HasTextPattern?.ToString() ?? $"\"{HasText}\""}");
        }

        if (HasNotText is not null || HasNotTextPattern is not null)
        {
            parts.Add($"hasNotText: {HasNotTextPattern?.ToString() ?? $"\"{HasNotText}\""}");
        }

        if (Has is not null)
        {
            parts.Add($"has: {Describe(Has)}");
        }

        if (HasNot is not null)
        {
            parts.Add($"hasNot: {Describe(HasNot)}");
        }

        return $"filter({string.Join(", ", parts)})";
    }
}

/// <summary>A .NET regular expression translated for evaluation in the page.</summary>
internal sealed record JsRegex(string Source, string Flags)
{
    public static JsRegex From(Regex regex)
    {
        ArgumentNullException.ThrowIfNull(regex);
        if ((regex.Options & (RegexOptions.IgnorePatternWhitespace | RegexOptions.RightToLeft)) != 0)
        {
            throw new NotSupportedException("Locator regular expressions run in the page and cannot use IgnorePatternWhitespace or RightToLeft.");
        }

        var flags = (regex.Options.HasFlag(RegexOptions.IgnoreCase) ? "i" : string.Empty)
            + (regex.Options.HasFlag(RegexOptions.Multiline) ? "m" : string.Empty)
            + (regex.Options.HasFlag(RegexOptions.Singleline) ? "s" : string.Empty);
        return new JsRegex(regex.ToString(), flags);
    }

    public override string ToString() => $"/{Source}/{Flags}";
}
