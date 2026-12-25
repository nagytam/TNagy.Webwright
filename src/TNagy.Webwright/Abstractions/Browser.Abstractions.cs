namespace TNagy.Webwright;

// Implementations of IBrowser whose results are typed as interfaces.
public sealed partial class Browser
{
    IReadOnlyList<IBrowserContext> IBrowser.Contexts => Contexts;

    async Task<IBrowserContext> IBrowser.NewContextAsync(BrowserNewContextOptions? options, CancellationToken cancellationToken) =>
        await NewContextAsync(options, cancellationToken).ConfigureAwait(false);

    async Task<IPage> IBrowser.NewPageAsync(BrowserNewContextOptions? options, CancellationToken cancellationToken) =>
        await NewPageAsync(options, cancellationToken).ConfigureAwait(false);
}
