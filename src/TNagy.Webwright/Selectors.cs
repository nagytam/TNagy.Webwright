using System.Collections.Concurrent;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Options for <see cref="Selectors.RegisterAsync(string, SelectorsRegisterOptions, System.Threading.CancellationToken)"/>.</summary>
public sealed class SelectorsRegisterOptions
{
    /// <summary>
    /// JavaScript that evaluates to an object with a <c>queryAll(root, selector)</c> function, or a <c>query(root,
    /// selector)</c> function that returns one element. <c>root</c> is the document or the element being searched.
    /// </summary>
    public string? Script { get; set; }

    /// <summary>A file holding the script, used when <see cref="Script"/> is not set.</summary>
    public string? Path { get; set; }
}

/// <summary>Settings for how locators find elements. One instance belongs to each <see cref="Playwright"/>.</summary>
public sealed class Selectors
{
    private static readonly HashSet<string> BuiltInNames = new(StringComparer.Ordinal)
    {
        "css", "xpath", "text", "role", "label", "placeholder", "alt", "title", "id", "data-testid", "data-test-id", "data-test",
        "visible", "nth", "has", "has-text", "has-not-text", "left-of", "right-of", "above", "below", "near",
    };

    private readonly ConcurrentDictionary<string, string> _engines = new(StringComparer.Ordinal);

    /// <summary>The attribute that <c>GetByTestId</c> reads. Defaults to <c>data-testid</c>.</summary>
    internal string TestIdAttribute { get; private set; } = "data-testid";

    /// <summary>The registered engines by name, read when a locator is made.</summary>
    internal IReadOnlyDictionary<string, string> Engines => _engines;

    /// <summary>
    /// Sets the attribute that <c>GetByTestId</c> reads, for example <c>data-qa</c>. Locators made before the call keep
    /// the attribute they were made with.
    /// </summary>
    public void SetTestIdAttribute(string attributeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(attributeName);
        TestIdAttribute = attributeName;
    }

    /// <summary>
    /// Registers a custom selector engine, used as <c>name=body</c> in locators. Locators made after the call use it;
    /// those made before keep the engine they were made with. Registering a name again replaces the engine. The script runs in the page, so it is subject to the page's Content Security Policy.
    /// </summary>
    public Task RegisterAsync(string name, SelectorsRegisterOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-zA-Z_0-9-]+$"))
        {
            throw new ArgumentException($"\"{name}\" is not a valid selector engine name.", nameof(name));
        }

        if (BuiltInNames.Contains(name))
        {
            throw new ArgumentException($"\"{name}\" is a built-in selector and cannot be registered.", nameof(name));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var script = options.Script
            ?? (options.Path is { } path ? File.ReadAllText(path) : null)
            ?? throw new ArgumentException("Set Script or Path.", nameof(options));
        if (string.IsNullOrWhiteSpace(script))
        {
            throw new ArgumentException("The engine script must not be empty.", nameof(options));
        }

        _engines[name] = script;
        return Task.CompletedTask;
    }
}
