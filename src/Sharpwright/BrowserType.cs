using Sharpwright.Internal;
using Sharpwright.Internal.Cdp;

namespace Sharpwright;

/// <summary>Launches Chromium-family browsers. Obtained from <see cref="Playwright.Chromium"/>.</summary>
public sealed class BrowserType
{
    private readonly Playwright _owner;

    internal BrowserType(Playwright owner) => _owner = owner;

    public string Name => "chromium";

    /// <summary>Starts a browser process and connects to it.</summary>
    public async Task<Browser> LaunchAsync(BrowserTypeLaunchOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new BrowserTypeLaunchOptions();
        var executable = ChromeExecutable.Resolve(options.ExecutablePath);
        var userDataDir = Path.Combine(Path.GetTempPath(), "sharpwright-" + Guid.NewGuid().ToString("N"));
        var arguments = BuildArguments(options, userDataDir);

        ChromeProcess? process = null;
        CdpConnection? connection = null;
        try
        {
            process = await ChromeProcess.StartAsync(
                executable, arguments, userDataDir, TimeSpan.FromMilliseconds(options.Timeout), cancellationToken).ConfigureAwait(false);

            var transport = await WebSocketTransport.ConnectAsync(process.WebSocketUrl, cancellationToken).ConfigureAwait(false);
            connection = new CdpConnection(transport);

            var browser = new Browser(connection, process);
            await browser.InitializeAsync(cancellationToken).ConfigureAwait(false);
            _owner.Track(browser);
            return browser;
        }
        catch
        {
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }

            process?.Dispose();
            throw;
        }
    }

    /// <summary>Builds the command line used to start the browser.</summary>
    internal static IReadOnlyList<string> BuildArguments(BrowserTypeLaunchOptions options, string userDataDir)
    {
        var arguments = new List<string>
        {
            "--remote-debugging-port=0",
            $"--user-data-dir={userDataDir}",
            "--no-first-run",
            "--no-default-browser-check",
            "--disable-background-networking",
            "--disable-default-apps",
            "--disable-extensions",
            "--disable-sync",
            "--disable-popup-blocking",
        };

        if (options.Headless)
        {
            arguments.Add("--headless");
        }

        if (!options.ChromiumSandbox)
        {
            arguments.Add("--no-sandbox");
        }

        arguments.AddRange(options.Args);
        return arguments;
    }
}
