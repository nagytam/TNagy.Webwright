namespace TNagy.Webwright;

/// <summary>Options for an assertion. Pass it where an assertion takes a timeout, as an alternative to the timeout.</summary>
public sealed class AssertionOptions
{
    /// <summary>How long to wait for the condition, in milliseconds. Null uses <see cref="Assertions.DefaultTimeout"/>.</summary>
    public double? Timeout { get; set; }
}
