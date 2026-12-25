namespace TNagy.Webwright;

/// <summary>
/// Members of <see cref="Locator"/> that Playwright names after the class itself. C# does not allow a class to declare
/// a member with its own name (CS0542), so this extension provides <c>Locator.Locator(selector)</c>. It is the same as
/// <see cref="Locator.Locate"/>.
/// </summary>
public static class LocatorExtensions
{
    /// <summary>Finds elements inside the elements of <paramref name="locator"/>. Same as <see cref="Locator.Locate"/>.</summary>
    public static Locator Locator(this Locator locator, string selector) => locator.Locate(selector);
}
