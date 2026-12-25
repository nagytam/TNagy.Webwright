namespace TNagy.Webwright;

// Implementations of IPage whose results are typed as interfaces.
public sealed partial class Page
{
    IBrowserContext IPage.Context => Context;

    IKeyboard IPage.Keyboard => Keyboard;

    IMouse IPage.Mouse => Mouse;

    IFrame IPage.MainFrame => MainFrame;

    IReadOnlyList<IFrame> IPage.Frames => Frames;

    ILocator IPage.Locator(string selector) => Locator(selector);

    ILocator IPage.GetByText(string text, bool exact) => GetByText(text, exact);

    ILocator IPage.GetByRole(string role, GetByRoleOptions? options) => GetByRole(role, options);

    ILocator IPage.GetByLabel(string text, bool exact) => GetByLabel(text, exact);

    ILocator IPage.GetByPlaceholder(string text, bool exact) => GetByPlaceholder(text, exact);

    ILocator IPage.GetByTestId(string testId) => GetByTestId(testId);

    ILocator IPage.GetByTitle(string text, bool exact) => GetByTitle(text, exact);

    ILocator IPage.GetByRole(AriaRole role, GetByRoleOptions? options) => GetByRole(role, options);

    ILocator IPage.GetByLabel(string text, GetByLabelOptions options) => GetByLabel(text, options);
}
