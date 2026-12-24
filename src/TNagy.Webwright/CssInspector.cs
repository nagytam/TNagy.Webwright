using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>One declaration of a CSS rule, such as <c>color: red</c>.</summary>
public sealed record CssProperty(string Name, string Value, bool Important);

/// <summary>A style rule that applies to an element.</summary>
/// <param name="Selector">The rule's selector list, or "style" for the element's style attribute.</param>
/// <param name="Origin">"regular" for page styles, "user-agent" for browser defaults, "inline" for the style attribute.</param>
/// <param name="StyleSheetUrl">The stylesheet's URL; empty for style elements and inline styles.</param>
/// <param name="Line">One-based line of the selector in its stylesheet, when known.</param>
/// <param name="Properties">The declarations written in the rule.</param>
public sealed record CssRule(string Selector, string Origin, string StyleSheetUrl, int? Line, IReadOnlyList<CssProperty> Properties);

/// <summary>Reads how CSS applies to elements, through the CSS domain that DevTools' Styles panel uses.</summary>
public sealed class CssInspector
{
    private readonly Page _page;
    private readonly Dictionary<string, string> _styleSheetUrls = new();

    internal CssInspector(Page page)
    {
        _page = page;
        page.Session.EventReceived += OnEvent;
    }

    /// <summary>The computed value of every CSS property of the element.</summary>
    public async Task<IReadOnlyDictionary<string, string>> ComputedStyleAsync(Locator locator, CancellationToken cancellationToken = default)
    {
        var nodeId = await PrepareAsync(locator, cancellationToken).ConfigureAwait(false);
        var response = await _page.Session.SendAsync("CSS.getComputedStyleForNode", new { nodeId }, cancellationToken).ConfigureAwait(false);
        return response.GetProperty("computedStyle").EnumerateArray().ToDictionary(
            p => p.GetProperty("name").GetString()!,
            p => p.GetProperty("value").GetString()!);
    }

    /// <summary>The rules matching the element, in cascade order (later rules win), ending with the style attribute.</summary>
    public async Task<IReadOnlyList<CssRule>> MatchedRulesAsync(Locator locator, CancellationToken cancellationToken = default)
    {
        var nodeId = await PrepareAsync(locator, cancellationToken).ConfigureAwait(false);
        var response = await _page.Session.SendAsync("CSS.getMatchedStylesForNode", new { nodeId }, cancellationToken).ConfigureAwait(false);
        var rules = new List<CssRule>();
        foreach (var match in response.GetProperty("matchedCSSRules").EnumerateArray())
        {
            var rule = match.GetProperty("rule");
            var id = rule.TryGetProperty("styleSheetId", out var sheet) ? sheet.GetString()! : string.Empty;
            var selectorList = rule.GetProperty("selectorList");
            int? line = null;
            if (selectorList.GetProperty("selectors")[0].TryGetProperty("range", out var range))
            {
                line = range.GetProperty("startLine").GetInt32() + 1;
            }

            string url;
            lock (_styleSheetUrls)
            {
                url = _styleSheetUrls.GetValueOrDefault(id, string.Empty);
            }

            rules.Add(new CssRule(
                selectorList.GetProperty("text").GetString()!,
                rule.GetProperty("origin").GetString()!,
                url,
                line,
                Properties(rule.GetProperty("style"))));
        }

        if (response.TryGetProperty("inlineStyle", out var inline) && Properties(inline) is { Count: > 0 } declared)
        {
            rules.Add(new CssRule("style", "inline", string.Empty, null, declared));
        }

        return rules;
    }

    /// <summary>
    /// Makes the element behave as if it were in the given states, such as "hover", "focus", "active" or "visited".
    /// Call with no states to stop forcing.
    /// </summary>
    public async Task ForcePseudoStateAsync(Locator locator, IEnumerable<string> states, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(states);
        var nodeId = await PrepareAsync(locator, cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("CSS.forcePseudoState", new { nodeId, forcedPseudoClasses = states.ToArray() }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<int> PrepareAsync(Locator locator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(locator);
        if (locator.Page != _page)
        {
            throw new ArgumentException("The locator belongs to another page.", nameof(locator));
        }

        await _page.Session.SendAsync("DOM.enable", null, cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("CSS.enable", null, cancellationToken).ConfigureAwait(false);
        return await SingleElement.NodeIdAsync(locator, cancellationToken).ConfigureAwait(false);
    }

    // Declarations the author wrote carry a source range or "important"; longhands expanded from shorthands do not.
    private static IReadOnlyList<CssProperty> Properties(JsonElement style)
    {
        var all = style.GetProperty("cssProperties").EnumerateArray().ToArray();
        var authored = all.Where(p => p.TryGetProperty("range", out _)).ToArray();
        return (authored.Length > 0 ? authored : all)
            .Where(p => !(p.TryGetProperty("disabled", out var disabled) && disabled.GetBoolean()))
            .Select(p =>
            {
                var important = p.TryGetProperty("important", out var flag) && flag.GetBoolean();
                var value = p.GetProperty("value").GetString()!;
                if (important)
                {
                    value = value.Replace("!important", string.Empty, StringComparison.OrdinalIgnoreCase).TrimEnd();
                }

                return new CssProperty(p.GetProperty("name").GetString()!, value, important);
            })
            .ToArray();
    }

    private void OnEvent(string method, JsonElement parameters)
    {
        if (method == "CSS.styleSheetAdded")
        {
            var header = parameters.GetProperty("header");
            var url = header.GetProperty("sourceURL").GetString() ?? string.Empty;
            var inline = header.TryGetProperty("isInline", out var flag) && flag.GetBoolean();
            lock (_styleSheetUrls)
            {
                _styleSheetUrls[header.GetProperty("styleSheetId").GetString()!] = inline ? string.Empty : url;
            }
        }
    }
}
