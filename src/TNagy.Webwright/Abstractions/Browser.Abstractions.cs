using TNagy.Webwright.Internal;
namespace TNagy.Webwright;

// Implementations of IBrowser whose results are typed as interfaces.
public sealed partial class Browser
{
    private readonly EventAdapters _interfaceEvents = new();

    event EventHandler<IBrowser>? IBrowser.Disconnected
    {
        add => Disconnected += _interfaceEvents.Add(nameof(Disconnected), value, () => new EventHandler<Browser>((s, e) => value!(s, e)));
        remove => Disconnected -= _interfaceEvents.Remove<EventHandler<Browser>>(nameof(Disconnected), value);
    }

    IReadOnlyList<IBrowserContext> IBrowser.Contexts => Contexts;

    async Task<IBrowserContext> IBrowser.NewContextAsync(BrowserNewContextOptions? options, CancellationToken cancellationToken) =>
        await NewContextAsync(options, cancellationToken).ConfigureAwait(false);

    async Task<IPage> IBrowser.NewPageAsync(BrowserNewContextOptions? options, CancellationToken cancellationToken) =>
        await NewPageAsync(options, cancellationToken).ConfigureAwait(false);
}
