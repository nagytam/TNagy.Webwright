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

    /// <inheritdoc/>
    public Locator Locator(string selector) => Owner.Enter().Locate(selector);

    /// <summary>Enters an iframe nested inside this one.</summary>
    public FrameLocator ChildFrameLocator(string selector) => Locator(selector).ContentFrame;

    /// <inheritdoc/>
    public Locator GetByText(string text, bool exact = false) => Owner.Enter().GetByText(text, exact);

    /// <inheritdoc/>
    public Locator GetByText(Regex text) => Owner.Enter().GetByText(text);

    /// <inheritdoc/>
    public Locator GetByRole(string role, GetByRoleOptions? options = null) => Owner.Enter().GetByRole(role, options);

    /// <inheritdoc/>
    public Locator GetByLabel(string text, bool exact = false) => Owner.Enter().GetByLabel(text, exact);

    /// <inheritdoc/>
    public Locator GetByLabel(Regex text) => Owner.Enter().GetByLabel(text);

    /// <inheritdoc/>
    public Locator GetByPlaceholder(string text, bool exact = false) => Owner.Enter().GetByPlaceholder(text, exact);

    /// <inheritdoc/>
    public Locator GetByPlaceholder(Regex text) => Owner.Enter().GetByPlaceholder(text);

    /// <inheritdoc/>
    public Locator GetByAltText(string text, bool exact = false) => Owner.Enter().GetByAltText(text, exact);

    /// <inheritdoc/>
    public Locator GetByAltText(Regex text) => Owner.Enter().GetByAltText(text);

    /// <inheritdoc/>
    public Locator GetByTestId(string testId) => Owner.Enter().GetByTestId(testId);

    /// <inheritdoc/>
    public Locator GetByTestId(Regex testId) => Owner.Enter().GetByTestId(testId);

    /// <inheritdoc/>
    public Locator GetByTitle(string text, bool exact = false) => Owner.Enter().GetByTitle(text, exact);

    /// <inheritdoc/>
    public Locator GetByTitle(Regex text) => Owner.Enter().GetByTitle(text);

    /// <summary>The first of several matching iframes.</summary>
    public FrameLocator First() => new(Owner.First());

    /// <summary>The frame in the last matching iframe element.</summary>
    public FrameLocator Last() => new(Owner.Last());

    /// <summary>The frame in the matching iframe element at this zero-based position.</summary>
    public FrameLocator Nth(int index) => new(Owner.Nth(index));
}
