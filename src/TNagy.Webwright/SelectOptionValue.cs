namespace TNagy.Webwright;

/// <summary>
/// An option of a select element to choose, by its value, its label or its index. Set one of them; when several are
/// set, the option must match all of them.
/// </summary>
public sealed class SelectOptionValue
{
    /// <summary>The option's value attribute.</summary>
    public string? Value { get; init; }

    /// <summary>The option's label (its text when it has no label attribute).</summary>
    public string? Label { get; init; }

    /// <summary>The option's zero-based position in the select.</summary>
    public int? Index { get; init; }

    /// <summary>Selects by value.</summary>
    public static implicit operator SelectOptionValue(string value) => new() { Value = value };
}
