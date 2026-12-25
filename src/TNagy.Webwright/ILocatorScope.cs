using System.Text.RegularExpressions;

namespace TNagy.Webwright;

/// <summary>
/// Somewhere elements can be located: a <see cref="Page"/>, a <see cref="Frame"/>, a <see cref="FrameLocator"/> or a
/// <see cref="TNagy.Webwright.Locator"/>. Take this in helpers and page objects that should work wherever their
/// markup is, whether that is the whole page, one row of a table or the inside of an iframe.
/// </summary>
/// <example>
/// <code>
/// static Task SignInAsync(ILocatorScope form, string email) =>
///     form.GetByLabel("Email").FillAsync(email);
/// </code>
/// </example>
public interface ILocatorScope
{
    /// <summary>Elements matching a selector: CSS by default, or <c>css=</c>, <c>xpath=</c>, <c>text=</c>.</summary>
    Locator Locator(string selector);

    /// <summary>Elements by their ARIA role and, optionally, accessible name and state.</summary>
    Locator GetByRole(string role, GetByRoleOptions? options = null);

    /// <summary>Elements by their text: a substring ignoring case, or the whole text when <paramref name="exact"/>.</summary>
    Locator GetByText(string text, bool exact = false);

    /// <inheritdoc cref="GetByText(string, bool)"/>
    Locator GetByText(Regex text);

    /// <summary>Form controls by the text of their label.</summary>
    Locator GetByLabel(string text, bool exact = false);

    /// <inheritdoc cref="GetByLabel(string, bool)"/>
    Locator GetByLabel(Regex text);

    /// <summary>Inputs by their placeholder.</summary>
    Locator GetByPlaceholder(string text, bool exact = false);

    /// <inheritdoc cref="GetByPlaceholder(string, bool)"/>
    Locator GetByPlaceholder(Regex text);

    /// <summary>Images and the like by their alternative text.</summary>
    Locator GetByAltText(string text, bool exact = false);

    /// <inheritdoc cref="GetByAltText(string, bool)"/>
    Locator GetByAltText(Regex text);

    /// <summary>Elements by their <c>data-testid</c> attribute.</summary>
    Locator GetByTestId(string testId);

    /// <inheritdoc cref="GetByTestId(string)"/>
    Locator GetByTestId(Regex testId);

    /// <summary>Elements by their <c>title</c> attribute.</summary>
    Locator GetByTitle(string text, bool exact = false);

    /// <inheritdoc cref="GetByTitle(string, bool)"/>
    Locator GetByTitle(Regex text);
}
