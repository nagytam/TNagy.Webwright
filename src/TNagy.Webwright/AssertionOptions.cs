namespace TNagy.Webwright;

/// <summary>
/// Options for an assertion. Pass one as the <c>options</c> argument of an assertion method, such as
/// <c>Expect(locator).ToBeVisibleAsync(new AssertionOptions { Timeout = 10_000 })</c>. It replaces the
/// <c>timeout</c> argument that the same method also takes.
/// </summary>
public sealed class AssertionOptions
{
    /// <summary>
    /// How long the assertion keeps retrying before it fails, in milliseconds. Null uses
    /// <see cref="Assertions.DefaultTimeout"/>.
    /// </summary>
    public double? Timeout { get; set; }
}
