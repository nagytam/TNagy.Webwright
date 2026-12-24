namespace TNagy.Webwright;

/// <summary>
/// Entry point of the library. Create one instance, launch browsers from <see cref="Chromium"/>,
/// and dispose it to close every browser it launched.
/// </summary>
public sealed class Playwright : IAsyncDisposable
{
    private readonly List<Browser> _browsers = new();

    private Playwright()
    {
        Chromium = new BrowserType(this);
    }

    /// <summary>Launcher for Chromium-family browsers.</summary>
    public BrowserType Chromium { get; }

    /// <summary>Context options for common phones, tablets and desktops: <c>playwright.Devices["iPhone 13"]</c>.</summary>
    public DeviceDescriptors Devices { get; } = new();

    /// <summary>Makes HTTP requests without a browser.</summary>
    public ApiRequest ApiRequest { get; } = new();

    /// <summary>Creates the library entry point. No Node.js installation is needed.</summary>
    public static Task<Playwright> CreateAsync() => Task.FromResult(new Playwright());

    internal void Track(Browser browser)
    {
        lock (_browsers)
        {
            _browsers.Add(browser);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Browser[] browsers;
        lock (_browsers)
        {
            browsers = _browsers.ToArray();
            _browsers.Clear();
        }

        foreach (var browser in browsers)
        {
            await browser.CloseAsync().ConfigureAwait(false);
        }
    }
}
