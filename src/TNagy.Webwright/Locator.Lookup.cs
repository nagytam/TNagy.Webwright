namespace TNagy.Webwright;

// Playwright-style overloads: an AriaRole instead of a role string, and options instead of a bool.
public sealed partial class Locator
{
    /// <summary>Elements by their ARIA role, inside the ones this locator matches.</summary>
    public Locator GetByRole(AriaRole role, GetByRoleOptions? options = null) => GetByRole(role.ToRoleName(), options);

    /// <summary>Elements by their label, with options, inside the ones this locator matches.</summary>
    public Locator GetByLabel(string text, GetByLabelOptions options) => GetByLabel(text, options.Exact);
}
