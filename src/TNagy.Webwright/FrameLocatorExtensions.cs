namespace TNagy.Webwright;

/// <summary>Members of <see cref="FrameLocator"/> that C# does not allow as class members, because they share the type's name.</summary>
public static class FrameLocatorExtensions
{
    /// <summary>Enters an iframe nested inside this one: <c>page.FrameLocator("#outer").FrameLocator("#inner")</c>.</summary>
    public static FrameLocator FrameLocator(this FrameLocator frameLocator, string selector)
    {
        ArgumentNullException.ThrowIfNull(frameLocator);
        return frameLocator.ChildFrameLocator(selector);
    }
}
