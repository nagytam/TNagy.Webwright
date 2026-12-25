using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

// Implementations of IBrowserContext whose results are typed as interfaces.
public sealed partial class BrowserContext
{
    IBrowser IBrowserContext.Browser => Browser;

    IReadOnlyList<IPage> IBrowserContext.Pages => Pages;

    async Task<IPage> IBrowserContext.NewPageAsync(CancellationToken cancellationToken) =>
        await NewPageAsync(cancellationToken).ConfigureAwait(false);

    async Task<IPage> IBrowserContext.WaitForPageAsync(double? timeout, CancellationToken cancellationToken) =>
        await WaitForPageAsync(timeout, cancellationToken).ConfigureAwait(false);

    async Task<IPage> IBrowserContext.RunAndWaitForPageAsync(Func<Task> action, double? timeout, CancellationToken cancellationToken) =>
        await RunAndWaitForPageAsync(action, timeout, cancellationToken).ConfigureAwait(false);

    private readonly EventAdapters _interfaceEvents = new();

    Task<CDPSession> IBrowserContext.NewCDPSessionAsync(IPage page, CancellationToken cancellationToken) =>
        NewCDPSessionAsync(Concrete.Of<Page>(page, nameof(page)), cancellationToken);

    event EventHandler<IPage>? IBrowserContext.Page
    {
        add => Page += _interfaceEvents.Add(nameof(Page), value, () => new EventHandler<Page>((s, e) => value!(s, e)));
        remove => Page -= _interfaceEvents.Remove<EventHandler<Page>>(nameof(Page), value);
    }

    event EventHandler<IBrowserContext>? IBrowserContext.Close
    {
        add => Close += _interfaceEvents.Add(nameof(Close), value, () => new EventHandler<BrowserContext>((s, e) => value!(s, e)));
        remove => Close -= _interfaceEvents.Remove<EventHandler<BrowserContext>>(nameof(Close), value);
    }
}
