using System.Text.RegularExpressions;

namespace TNagy.Webwright;

/// <summary>
/// A lazy reference to the document inside an iframe element. Locators created from it find the iframe and
/// enter it every time they are used, so they work across navigations of the frame.
/// </summary>
public sealed class FrameLocator : ILocatorScope
{
    internal FrameLocator(Locator owner) => Owner = owner;

    /// <summary>The iframe element itself.</summary>
    public Locator Owner { get; }

    public Locator Locator(string selector) => Owner.Enter().Locate(selector);

    /// <summary>Enters an iframe nested inside this one.</summary>
    public FrameLocator ChildFrameLocator(string selector) => Locator(selector).ContentFrame;

    public Locator GetByText(string text, bool exact = false) => Owner.Enter().GetByText(text, exact);

    public Locator GetByText(Regex text) => Owner.Enter().GetByText(text);

    public Locator GetByRole(string role, GetByRoleOptions? options = null) => Owner.Enter().GetByRole(role, options);

    public Locator GetByLabel(string text, bool exact = false) => Owner.Enter().GetByLabel(text, exact);

    public Locator GetByLabel(Regex text) => Owner.Enter().GetByLabel(text);

    public Locator GetByPlaceholder(string text, bool exact = false) => Owner.Enter().GetByPlaceholder(text, exact);

    public Locator GetByPlaceholder(Regex text) => Owner.Enter().GetByPlaceholder(text);

    public Locator GetByAltText(string text, bool exact = false) => Owner.Enter().GetByAltText(text, exact);

    public Locator GetByAltText(Regex text) => Owner.Enter().GetByAltText(text);

    public Locator GetByTestId(string testId) => Owner.Enter().GetByTestId(testId);

    public Locator GetByTestId(Regex testId) => Owner.Enter().GetByTestId(testId);

    public Locator GetByTitle(string text, bool exact = false) => Owner.Enter().GetByTitle(text, exact);

    public Locator GetByTitle(Regex text) => Owner.Enter().GetByTitle(text);

    /// <summary>The first of several matching iframes.</summary>
    public FrameLocator First() => new(Owner.First());

    public FrameLocator Last() => new(Owner.Last());

    public FrameLocator Nth(int index) => new(Owner.Nth(index));
}
