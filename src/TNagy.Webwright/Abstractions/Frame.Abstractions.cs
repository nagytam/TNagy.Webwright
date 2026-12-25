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
}
