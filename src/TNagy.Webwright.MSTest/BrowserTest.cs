using System.Collections.Concurrent;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TNagy.Webwright.MSTest;

/// <summary>
/// Base class for tests that need a browser. The tests of a class share one, launched with the
/// <see cref="LaunchOptions"/> of the first that runs and closed after the last.
/// </summary>
public abstract class BrowserTest
{
    private static readonly ConcurrentDictionary<string, Lazy<Task<(Playwright Playwright, Browser Browser)>>> Browsers = new();

    /// <summary>Set by MSTest.</summary>
    public TestContext TestContext { get; set; } = null!;

    public Browser Browser { get; private set; } = null!;

    /// <summary>How the class's browser is launched.</summary>
    protected virtual BrowserTypeLaunchOptions LaunchOptions => new();

    /// <summary>Download Chrome for Testing with <see cref="ChromeInstaller"/> when no Chrome is installed. Off by default, and ignored
    /// for the Edge channels.</summary>
    protected virtual bool DownloadChromeIfMissing => false;

    [TestInitialize]
    public async Task InitializeBrowserAsync()
    {
        var key = TestContext.FullyQualifiedTestClassName!;
        var entry = Browsers.GetOrAdd(key, _ => new(LaunchAsync));
        try
        {
            Browser = (await entry.Value.ConfigureAwait(false)).Browser;
        }
        catch
        {
            // The next test tries again.
            Browsers.TryRemove(new(key, entry));
            throw;
        }
    }

    [ClassCleanup(InheritanceBehavior.BeforeEachDerivedClass)]
    public static async Task CloseBrowserAsync(TestContext context)
    {
        if (Browsers.TryRemove(context.FullyQualifiedTestClassName!, out var entry) && entry.Value.IsCompletedSuccessfully)
        {
            var (playwright, browser) = entry.Value.Result;
            await browser.DisposeAsync().ConfigureAwait(false);
            await playwright.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<(Playwright, Browser)> LaunchAsync()
    {
        var options = LaunchOptions;
        // Only Chrome can be downloaded; another channel must not be swapped for it.
        if (DownloadChromeIfMissing && options.Channel is null or "" or "chrome")
        {
            options.ExecutablePath ??= await ChromeInstaller.EnsureInstalledAsync(cancellationToken: TestContext.CancellationToken).ConfigureAwait(false);
        }

        var playwright = await Playwright.CreateAsync().ConfigureAwait(false);
        try
        {
            return (playwright, await playwright.Chromium.LaunchAsync(options).ConfigureAwait(false));
        }
        catch
        {
            await playwright.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
