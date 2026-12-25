using System.Text;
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

    /// <summary>The registered selector engine an "engine" step runs, and its script.</summary>
    public string? Engine { get; init; }

    public string? Source { get; init; }

    /// <summary>ARIA states a "role" step requires, as strings: "checked" -> "true", "level" -> "2".</summary>
    public IReadOnlyDictionary<string, string>? States { get; init; }

    /// <summary>The other locator of an "and" or "or" step.</summary>
    public IReadOnlyList<LocatorStep>? Inner { get; init; }

    public IReadOnlyList<LocatorStep>? Has { get; init; }

    public IReadOnlyList<LocatorStep>? HasNot { get; init; }

    public string? HasNotText { get; init; }

    public JsRegex? HasTextPattern { get; init; }

    public JsRegex? HasNotTextPattern { get; init; }

    /// <summary>The attribute a "testid" step reads. Set from <see cref="Selectors.TestIdAttribute"/> when the locator is made.</summary>
    public string? Attribute { get; init; }

    /// <summary>
    /// Parses a selector into the steps of a chain. Supports css (default), "css=", "xpath=", "//", "text=" and
    /// "role=", chained with " &gt;&gt; ". After a part, the pseudo-classes ":visible", ":has-text(...)" and
    /// ":has-not-text(...)" narrow it further.
    /// </summary>
    public static IReadOnlyList<LocatorStep> ParseChain(string selector, IReadOnlyDictionary<string, string>? engines = null)
    {
        if (string.IsNullOrWhiteSpace(selector))
        {
            throw new ArgumentException("A selector must not be empty.", nameof(selector));
        }

        var steps = new List<LocatorStep>();
        foreach (var part in SplitChain(selector))
        {
            steps.AddRange(ParsePart(part, selector, engines));
        }

        return steps;
    }

    /// <summary>Parses a selector that is a single step; see <see cref="ParseChain"/>.</summary>
    public static LocatorStep ParseSelector(string selector)
    {
        var steps = ParseChain(selector);
        if (steps.Count != 1)
        {
            throw new ArgumentException($"\"{selector}\" is a chain of {steps.Count} steps; use ParseChain.", nameof(selector));
        }

        return steps[0];
    }

    private static List<string> SplitChain(string selector)
    {
        var parts = new List<string>();
        char? quote = null;
        var depth = 0;
        var start = 0;
        for (var i = 0; i < selector.Length; i++)
        {
            var c = selector[i];
            if (quote is { } open)
            {
                if (c == open)
                {
                    quote = null;
                }

                continue;
            }

            switch (c)
            {
                case '"' or '\'':
                    quote = c;
                    break;
                case '(' or '[':
                    depth++;
                    break;
                case ')' or ']':
                    depth--;
                    break;
                case '>' when depth == 0 && i + 1 < selector.Length && selector[i + 1] == '>':
                    parts.Add(selector[start..i]);
                    start = i + 2;
                    i++;
                    break;
            }
        }

        parts.Add(selector[start..]);
        return parts;
    }

    private static IEnumerable<LocatorStep> ParsePart(string part, string selector, IReadOnlyDictionary<string, string>? engines)
    {
        var text = part.Trim();
        var element = new StringBuilder();
        var pseudo = new List<LocatorStep>();
        for (var i = 0; i < text.Length;)
        {
            var c = text[i];
            if (c is '"' or '\'')
            {
                var end = text.IndexOf(c, i + 1);
                if (end < 0)
                {
                    throw new ArgumentException($"\"{selector}\" has an unclosed quote.", nameof(selector));
                }

                element.Append(text, i, end - i + 1);
                i = end + 1;
            }
            else if (text.AsSpan(i).StartsWith(":visible", StringComparison.Ordinal))
            {
                pseudo.Add(new LocatorStep("visible", Value: "true"));
                i += ":visible".Length;
            }
            else if (text.AsSpan(i).StartsWith(":has-text(", StringComparison.Ordinal)
                || text.AsSpan(i).StartsWith(":has-not-text(", StringComparison.Ordinal))
            {
                var hasNot = text.AsSpan(i).StartsWith(":has-not-text(", StringComparison.Ordinal);
                var open = text.IndexOf('(', i);
                var close = FindClosing(text, open, ')');
                var argument = Unquote(text[(open + 1)..close].Trim());
                pseudo.Add(hasNot
                    ? new LocatorStep("filter") { HasNotText = argument }
                    : new LocatorStep("filter", HasText: argument));
                i = close + 1;
            }
            else
            {
                element.Append(c);
                i++;
            }
        }

        var body = element.ToString().Trim();
        if (body.Length == 0)
        {
            throw new ArgumentException($"\"{selector}\" has a part that selects no element.", nameof(selector));
        }

        var steps = new List<LocatorStep> { ParseSingle(body, engines) };
        steps.AddRange(pseudo);
        return steps;
    }

    private static LocatorStep ParseSingle(string body, IReadOnlyDictionary<string, string>? engines)
    {
        if (body.StartsWith("role=", StringComparison.Ordinal))
        {
            return ParseRole(body["role=".Length..]);
        }

        if (body.StartsWith("xpath=", StringComparison.Ordinal))
        {
            return new LocatorStep("xpath", body["xpath=".Length..]);
        }

        if (body.StartsWith("//", StringComparison.Ordinal) || body.StartsWith("(//", StringComparison.Ordinal))
        {
            return new LocatorStep("xpath", body);
        }

        if (body.StartsWith("text=", StringComparison.Ordinal))
        {
            var text = body["text=".Length..];
            if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
            {
                return new LocatorStep("text", text[1..^1], Exact: true);
            }

            return new LocatorStep("text", text);
        }

        if (ParseEngine(body, engines) is { } engine)
        {
            return engine;
        }

        return new LocatorStep("css", body.StartsWith("css=", StringComparison.Ordinal) ? body["css=".Length..] : body);
    }

    /// <summary>
    /// "name=body" for a selector engine registered under <paramref name="name"/>. The engine's script travels with the
    /// step, so the page can run it without the registry.
    /// </summary>
    private static LocatorStep? ParseEngine(string body, IReadOnlyDictionary<string, string>? engines)
    {
        var equals = body.IndexOf('=');
        if (equals <= 0 || engines is null)
        {
            return null;
        }

        var name = body[..equals];
        return engines.TryGetValue(name, out var script)
            ? new LocatorStep("engine", body[(equals + 1)..]) { Engine = name, Source = script }
            : null;
    }

    /// <summary>"role=button[name=\"Save\"][checked][level=2]": the role, then bracketed attributes.</summary>
    private static LocatorStep ParseRole(string body)
    {
        var bracket = body.IndexOf('[');
        var role = (bracket < 0 ? body : body[..bracket]).Trim();
        if (role.Length == 0)
        {
            throw new ArgumentException("A role selector needs a role, such as role=button.", nameof(body));
        }

        string? name = null;
        var exact = false;
        var includeHidden = false;
        Dictionary<string, string>? states = null;
        for (var i = bracket < 0 ? body.Length : bracket; i < body.Length;)
        {
            if (char.IsWhiteSpace(body[i]))
            {
                i++;
                continue;
            }

            if (body[i] != '[')
            {
                throw new ArgumentException($"Unexpected \"{body[i..]}\" in the role selector \"{body}\".", nameof(body));
            }

            var close = FindClosing(body, i, ']');
            var attribute = body[(i + 1)..close].Trim();
            i = close + 1;
            var eq = attribute.IndexOf('=');
            var key = (eq < 0 ? attribute : attribute[..eq]).Trim().ToLowerInvariant();
            var value = eq < 0 ? null : attribute[(eq + 1)..].Trim();
            switch (key)
            {
                case "name":
                    name = Unquote(StripCaseFlag(value ?? throw new ArgumentException("[name] needs a value.", nameof(body))));
                    break;
                case "exact":
                    exact = true;
                    break;
                case "include-hidden":
                    includeHidden = value is null or "true";
                    break;
                case "level":
                    (states ??= new())[key] = Unquote(value ?? throw new ArgumentException("[level] needs a number.", nameof(body)));
                    break;
                case "checked" or "disabled" or "expanded" or "pressed" or "selected":
                    (states ??= new())[key] = value is null ? "true" : Unquote(value);
                    break;
                default:
                    throw new ArgumentException($"Unknown role selector attribute \"{key}\".", nameof(body));
            }
        }

        return new LocatorStep("role", Role: role, Name: name, Exact: exact)
        {
            States = states,
            IncludeHidden = includeHidden,
        };
    }

    private static string StripCaseFlag(string value)
    {
        if (value.EndsWith(" s", StringComparison.Ordinal))
        {
            throw new NotSupportedException("Case-sensitive role names are not supported.");
        }

        return value.EndsWith(" i", StringComparison.Ordinal) ? value[..^2].TrimEnd() : value;
    }

    private static string Unquote(string value) =>
        value.Length >= 2 && (value[0] is '"' or '\'') && value[^1] == value[0] ? value[1..^1] : value;

    /// <summary>The index of <paramref name="close"/> that ends the group opened at <paramref name="open"/>, skipping quoted text.</summary>
    private static int FindClosing(string text, int open, char close)
    {
        char? quote = null;
        for (var i = open + 1; i < text.Length; i++)
        {
            var c = text[i];
            if (quote is { } q)
            {
                if (c == q)
                {
                    quote = null;
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == close)
            {
                return i;
            }
        }

        throw new ArgumentException($"\"{text}\" has no closing '{close}'.", nameof(text));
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
        "visible" => Value == "false" ? "visible=false" : "visible",
        "engine" => $"{Engine}={Value}",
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
