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
}
