using System.Text.RegularExpressions;

namespace TNagy.Webwright;

// Implementations of IFrame whose results are typed as interfaces.
public sealed partial class Frame
{
    IPage IFrame.Page => Page;

    IFrame? IFrame.ParentFrame => ParentFrame;

    ILocator IFrame.Locator(string selector) => Locator(selector);

    ILocator IFrame.GetByText(string text, bool exact) => GetByText(text, exact);

    ILocator IFrame.GetByRole(string role, GetByRoleOptions? options) => GetByRole(role, options);

    ILocator IFrame.GetByLabel(string text, bool exact) => GetByLabel(text, exact);

    ILocator IFrame.GetByPlaceholder(string text, bool exact) => GetByPlaceholder(text, exact);

    ILocator IFrame.GetByTestId(string testId) => GetByTestId(testId);

    ILocator IFrame.GetByTitle(string text, bool exact) => GetByTitle(text, exact);

    ILocator IFrame.GetByRole(AriaRole role, GetByRoleOptions? options) => GetByRole(role, options);

    ILocator IFrame.GetByLabel(string text, GetByLabelOptions options) => GetByLabel(text, options);

    IReadOnlyList<IFrame> IFrame.ChildFrames => ChildFrames;

    ILocator IFrame.GetByAltText(Regex text) =>
        GetByAltText(text);

    ILocator IFrame.GetByAltText(string text, bool exact) =>
        GetByAltText(text, exact);

    ILocator IFrame.GetByLabel(Regex text) =>
        GetByLabel(text);

    ILocator IFrame.GetByPlaceholder(Regex text) =>
        GetByPlaceholder(text);

    ILocator IFrame.GetByTestId(Regex testId) =>
        GetByTestId(testId);

    ILocator IFrame.GetByText(Regex text) =>
        GetByText(text);

    ILocator IFrame.GetByTitle(Regex text) =>
        GetByTitle(text);
}
