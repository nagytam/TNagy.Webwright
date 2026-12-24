using TNagy.Webwright.Internal;

namespace TNagy.Webwright.Tests.Infrastructure;

/// <summary>
/// One Playwright instance and one headless browser shared by all browser tests in the assembly.
/// Each test gets its own context and page. When no Chrome is installed, <see cref="IsAvailable"/> is false and tests report inconclusive.
/// </summary>
public static class SharedBrowser
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Playwright? _playwright;
    private static Browser? _browser;
    private static TestServer? _server;
    private static string? _unavailableReason;

    public static bool IsAvailable
    {
        get
        {
            try
            {
                ChromeExecutable.Resolve(null);
                return true;
            }
            catch (BrowserNotFoundException)
            {
                return false;
            }
        }
    }

    public static async Task<Browser?> GetBrowserAsync()
    {
        if (_browser is { IsConnected: true })
        {
            return _browser;
        }

        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_browser is { IsConnected: true })
            {
                return _browser;
            }

            if (!IsAvailable)
            {
                _unavailableReason = "No Chrome executable found. Install Chrome or set WEBWRIGHT_CHROME to run browser tests.";
                return null;
            }

            _playwright ??= await Playwright.CreateAsync().ConfigureAwait(false);
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true }).ConfigureAwait(false);
            return _browser;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static string UnavailableReason => _unavailableReason ?? "Chrome is not available.";

    public static async Task<TestServer> GetServerAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _server ??= TestServer.Start();
            return _server;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task ShutdownAsync()
    {
        if (_browser is not null)
        {
            await _browser.CloseAsync().ConfigureAwait(false);
            _browser = null;
        }

        if (_playwright is not null)
        {
            await _playwright.DisposeAsync().ConfigureAwait(false);
            _playwright = null;
        }

        if (_server is not null)
        {
            await _server.DisposeAsync().ConfigureAwait(false);
            _server = null;
        }
    }
}
