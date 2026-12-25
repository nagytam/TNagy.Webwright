namespace TNagy.Webwright;

// Implementations of IBrowserType whose results are typed as interfaces.
public sealed partial class BrowserType
{
    async Task<IBrowser> IBrowserType.LaunchAsync(BrowserTypeLaunchOptions? options, CancellationToken cancellationToken) =>
        await LaunchAsync(options, cancellationToken).ConfigureAwait(false);

    async Task<IBrowserContext> IBrowserType.LaunchPersistentContextAsync(
        string userDataDir, BrowserTypeLaunchPersistentContextOptions? options, CancellationToken cancellationToken) =>
        await LaunchPersistentContextAsync(userDataDir, options, cancellationToken).ConfigureAwait(false);

    async Task<IBrowser> IBrowserType.ConnectOverCDPAsync(string endpointUrl, ConnectOverCDPOptions? options, CancellationToken cancellationToken) =>
        await ConnectOverCDPAsync(endpointUrl, options, cancellationToken).ConfigureAwait(false);
}
