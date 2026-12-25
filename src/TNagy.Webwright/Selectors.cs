namespace TNagy.Webwright;

/// <summary>Settings for how locators find elements. One instance belongs to each <see cref="Playwright"/>.</summary>
public sealed class Selectors
{
    /// <summary>The attribute that <c>GetByTestId</c> reads. Defaults to <c>data-testid</c>.</summary>
    internal string TestIdAttribute { get; private set; } = "data-testid";

    /// <summary>
    /// Sets the attribute that <c>GetByTestId</c> reads, for example <c>data-qa</c>. Locators made before the call keep
    /// the attribute they were made with.
    /// </summary>
    public void SetTestIdAttribute(string attributeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(attributeName);
        TestIdAttribute = attributeName;
    }
}
