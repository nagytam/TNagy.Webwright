namespace TNagy.Webwright.Tests.Infrastructure;

/// <summary>
/// Base class for browser tests: opens a fresh context and page per test and closes them afterwards.
/// Tests are marked inconclusive (not failed) when no browser is installed.
/// </summary>
public abstract class BrowserTestBase
{
    protected BrowserContext Context { get; private set; } = null!;

    protected Page Page { get; private set; } = null!;

    protected TestServer Server { get; private set; } = null!;

    protected Browser Browser { get; private set; } = null!;

    [TestInitialize]
    public async Task SetUpBrowserAsync()
    {
        var browser = await SharedBrowser.GetBrowserAsync().ConfigureAwait(false);
        if (browser is null)
        {
            Assert.Inconclusive(SharedBrowser.UnavailableReason);
        }

        Browser = browser!;
        Server = await SharedBrowser.GetServerAsync().ConfigureAwait(false);
        Context = await Browser.NewContextAsync().ConfigureAwait(false);
        Page = await Context.NewPageAsync().ConfigureAwait(false);
        Page.SetDefaultTimeout(15_000);
    }

    [TestCleanup]
    public async Task TearDownBrowserAsync()
    {
        if (Context is not null)
        {
            await Context.CloseAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Loads an HTML document into the page without going through the network.</summary>
    protected Task SetHtmlAsync(string html) => Page.SetContentAsync(html);
}

[TestClass]
public static class AssemblyLifecycle
{
    /// <summary>
    /// With WEBWRIGHT_DOWNLOAD_CHROME=1, downloads Chrome for Testing before the run when no Chrome is installed.
    /// Without it nothing is downloaded and browser tests report inconclusive.
    /// </summary>
    [AssemblyInitialize]
    public static async Task InitializeAsync(TestContext context)
    {
        if (Environment.GetEnvironmentVariable("WEBWRIGHT_DOWNLOAD_CHROME") == "1")
        {
            var path = await ChromeInstaller.EnsureInstalledAsync(cancellationToken: context.CancellationToken).ConfigureAwait(false);
            context.WriteLine($"Chrome: {path}");
        }
    }

    [AssemblyCleanup]
    public static Task Cleanup() => SharedBrowser.ShutdownAsync();
}
