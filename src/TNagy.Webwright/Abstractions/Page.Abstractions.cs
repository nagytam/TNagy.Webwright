using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;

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

    private readonly EventAdapters _interfaceEvents = new();

    Task IPage.AddLocatorHandlerAsync(ILocator locator, Func<ILocator, Task> handler, LocatorHandlerOptions? options) =>
        AddLocatorHandlerAsync(Concrete.Of<Locator>(locator, nameof(locator)), locator => handler(locator), options);

    event EventHandler<IPage>? IPage.Close
    {
        add => Close += _interfaceEvents.Add(nameof(Close), value, () => new EventHandler<Page>((sender, e) => value!(sender, e)));
        remove => Close -= _interfaceEvents.Remove<EventHandler<Page>>(nameof(Close), value);
    }

    event EventHandler<IPage>? IPage.Crash
    {
        add => Crash += _interfaceEvents.Add(nameof(Crash), value, () => new EventHandler<Page>((sender, e) => value!(sender, e)));
        remove => Crash -= _interfaceEvents.Remove<EventHandler<Page>>(nameof(Crash), value);
    }

    event EventHandler<IFrame>? IPage.FrameAttached
    {
        add => FrameAttached += _interfaceEvents.Add(nameof(FrameAttached), value, () => new EventHandler<Frame>((sender, e) => value!(sender, e)));
        remove => FrameAttached -= _interfaceEvents.Remove<EventHandler<Frame>>(nameof(FrameAttached), value);
    }

    IFrame? IPage.FrameByUrl(string url) =>
        FrameByUrl(url);

    IFrame? IPage.FrameByUrl(Regex url) =>
        FrameByUrl(url);

    IFrame? IPage.FrameByUrl(Func<string, bool> predicate) =>
        FrameByUrl(predicate);

    event EventHandler<IFrame>? IPage.FrameDetached
    {
        add => FrameDetached += _interfaceEvents.Add(nameof(FrameDetached), value, () => new EventHandler<Frame>((sender, e) => value!(sender, e)));
        remove => FrameDetached -= _interfaceEvents.Remove<EventHandler<Frame>>(nameof(FrameDetached), value);
    }

    event EventHandler<IFrame>? IPage.FrameNavigated
    {
        add => FrameNavigated += _interfaceEvents.Add(nameof(FrameNavigated), value, () => new EventHandler<Frame>((sender, e) => value!(sender, e)));
        remove => FrameNavigated -= _interfaceEvents.Remove<EventHandler<Frame>>(nameof(FrameNavigated), value);
    }

    ILocator IPage.GetByAltText(Regex text) =>
        GetByAltText(text);

    ILocator IPage.GetByAltText(string text, bool exact) =>
        GetByAltText(text, exact);

    ILocator IPage.GetByLabel(Regex text) =>
        GetByLabel(text);

    ILocator IPage.GetByPlaceholder(Regex text) =>
        GetByPlaceholder(text);

    ILocator IPage.GetByTestId(Regex testId) =>
        GetByTestId(testId);

    ILocator IPage.GetByText(Regex text) =>
        GetByText(text);

    ILocator IPage.GetByTitle(Regex text) =>
        GetByTitle(text);

    event EventHandler<IPage>? IPage.Popup
    {
        add => Popup += _interfaceEvents.Add(nameof(Popup), value, () => new EventHandler<Page>((sender, e) => value!(sender, e)));
        remove => Popup -= _interfaceEvents.Remove<EventHandler<Page>>(nameof(Popup), value);
    }

    Task IPage.RemoveLocatorHandlerAsync(ILocator locator) =>
        RemoveLocatorHandlerAsync(Concrete.Of<Locator>(locator, nameof(locator)));

    async Task<IPage> IPage.RunAndWaitForPopupAsync(Func<Task> action, double? timeout, CancellationToken cancellationToken) =>
        await RunAndWaitForPopupAsync(action, timeout, cancellationToken).ConfigureAwait(false);

    async Task<IPage> IPage.WaitForPopupAsync(double? timeout, CancellationToken cancellationToken) =>
        await WaitForPopupAsync(timeout, cancellationToken).ConfigureAwait(false);
}
