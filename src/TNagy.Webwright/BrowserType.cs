using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>Launches Chromium-family browsers. Obtained from <see cref="Playwright.Chromium"/>.</summary>
public sealed partial class BrowserType : IBrowserType
{
    private readonly Playwright _owner;

    internal BrowserType(Playwright owner) => _owner = owner;

    /// <summary>"chromium".</summary>
    public string Name => "chromium";

    /// <summary>Starts a browser process and connects to it.</summary>
    public Task<Browser> LaunchAsync(BrowserTypeLaunchOptions? options = null, CancellationToken cancellationToken = default)
    {
        var userDataDir = Path.Combine(Path.GetTempPath(), "webwright-" + Guid.NewGuid().ToString("N"));
        return StartAsync(options ?? new BrowserTypeLaunchOptions(), userDataDir, ownsUserDataDir: true, null, cancellationToken);
    }

    /// <summary>
    /// Starts a browser on a profile directory that keeps cookies, storage and settings between runs, and returns its
    /// default context. Closing the context closes the browser. The directory is created when missing and is never
    /// deleted. It must not be in use by a running browser, and recent Chrome versions refuse the profile Chrome
    /// itself uses by default.
    /// </summary>
    public async Task<BrowserContext> LaunchPersistentContextAsync(
        string userDataDir, BrowserTypeLaunchPersistentContextOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userDataDir);
        options = (BrowserTypeLaunchPersistentContextOptions)(options?.Clone() ?? new BrowserTypeLaunchPersistentContextOptions());
        if (options.StorageState is not null || options.StorageStatePath is not null)
        {
            throw new ArgumentException("A persistent context starts with the storage of its directory.", nameof(options));
        }

        await Browser.ValidateAsync(options, cancellationToken).ConfigureAwait(false);
        var extensions = options.Extensions.Select(Path.GetFullPath).ToArray();
        if (extensions.FirstOrDefault(e => !File.Exists(Path.Combine(e, "manifest.json"))) is { } invalid)
        {
            throw new ArgumentException($"\"{invalid}\" is not an extension directory: it has no manifest.json.", nameof(options));
        }

        var launch = new BrowserTypeLaunchOptions
        {
            Headless = options.Headless,
            ExecutablePath = options.ExecutablePath,
            Channel = options.Channel,
            Timeout = options.Timeout,
            ChromiumSandbox = options.ChromiumSandbox,
            Proxy = options.Proxy,
            FakeMedia = options.FakeMedia,
            SlowMo = options.SlowMo,
            Env = options.Env,
            IgnoreDefaultArgs = options.IgnoreDefaultArgs,
            IgnoreAllDefaultArgs = options.IgnoreAllDefaultArgs,
            ArtifactsDir = options.ArtifactsDir,
            DownloadsPath = options.DownloadsPath,
            TracesDir = options.TracesDir,
            HandleSIGINT = options.HandleSIGINT,
            HandleSIGTERM = options.HandleSIGTERM,
            HandleSIGHUP = options.HandleSIGHUP,
        };
        foreach (var argument in options.Args)
        {
            launch.Args.Add(argument);
        }

        var browser = await StartAsync(
            launch, Path.GetFullPath(userDataDir), ownsUserDataDir: false, options, cancellationToken).ConfigureAwait(false);
        try
        {
            var context = browser.Contexts[0];
            await Browser.SetUpContextAsync(context, options, null, cancellationToken).ConfigureAwait(false);

            var ids = new List<string>();
            foreach (var extension in extensions)
            {
                var loaded = await browser.Connection.SendAsync(
                    "Extensions.loadUnpacked", new { path = extension }, null, cancellationToken).ConfigureAwait(false);
                ids.Add(loaded.GetProperty("id").GetString()!);
            }

            context.ExtensionIds = ids;

            // The tab the browser starts with.
            await Waiter.PollAsync(
                _ => Task.FromResult(context.Pages.Count > 0 ? Attempt<bool>.Done(true) : Attempt<bool>.Pending("no page yet")),
                options.Timeout,
                "waiting for the first page",
                cancellationToken).ConfigureAwait(false);
            return context;
        }
        catch
        {
            await browser.CloseAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Connects to a Chromium browser that is already running with remote debugging enabled. Its default context,
    /// with the open tabs, is the first of <see cref="Browser.Contexts"/>. Closing the returned browser disconnects
    /// and leaves the running one as it was.
    /// </summary>
    /// <param name="endpointUrl">"http://localhost:9222", or the ws:// address of the browser.</param>
    /// <param name="options">Connection options.</param>
    /// <param name="cancellationToken">Cancels the connection attempt.</param>
    public async Task<Browser> ConnectOverCDPAsync(
        string endpointUrl, ConnectOverCDPOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(endpointUrl);
        options ??= new ConnectOverCDPOptions();
        CdpConnection? connection = null;
        Browser? browser = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(options.Timeout));
        try
        {
            var webSocketUrl = await ResolveEndpointAsync(endpointUrl, options, timeout.Token).ConfigureAwait(false);
            var transport = await WebSocketTransport.ConnectAsync(webSocketUrl, timeout.Token, options.Headers).ConfigureAwait(false);
            connection = new CdpConnection(transport);
            browser = new Browser(connection, null, ownsUserDataDir: false) { Selectors = _owner.Selectors };
            await browser.InitializeAsync(timeout.Token, new BrowserNewContextOptions { ViewportSize = null, ColorScheme = ColorScheme.NoOverride }).ConfigureAwait(false);
            if (options.AcceptDownloads)
            {
                await browser.Contexts[0].ConfigureDownloadsAsync(timeout.Token).ConfigureAwait(false);
            }

            await browser.Contexts[0].WaitForExistingPagesAsync(TimeSpan.FromMilliseconds(options.Timeout), cancellationToken).ConfigureAwait(false);
            _owner.Track(browser);
            return browser;
        }
        catch (Exception ex)
        {
            // Only the connection: the browser is not ours to close.
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }

            if (ex is WebwrightException || cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw new WebwrightException($"Could not connect to \"{endpointUrl}\": {ex.Message}", ex);
        }
    }

    private static async Task<Uri> ResolveEndpointAsync(string endpointUrl, ConnectOverCDPOptions options, CancellationToken cancellationToken)
    {
        var endpoint = new Uri(endpointUrl, UriKind.Absolute);
        if (endpoint.Scheme is "ws" or "wss")
        {
            return endpoint;
        }

        using var client = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(endpoint, "/json/version/"));
        foreach (var (name, value) in options.Headers ?? HttpHeaders.Empty)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var version = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        return new Uri(version.RootElement.GetProperty("webSocketDebuggerUrl").GetString()!);
    }

    private async Task<Browser> StartAsync(
        BrowserTypeLaunchOptions options,
        string userDataDir,
        bool ownsUserDataDir,
        BrowserTypeLaunchPersistentContextOptions? persistent,
        CancellationToken cancellationToken)
    {
        var executable = ChromeExecutable.Resolve(options.ExecutablePath, options.Channel);
        var arguments = BuildArguments(options, userDataDir, ChromeExecutable.IsEdge(executable)).ToList();
        if (persistent is not null)
        {
            if (persistent.Extensions.Count > 0)
            {
                arguments.Remove("--disable-extensions");
                arguments.Add("--enable-unsafe-extension-debugging");
            }

            arguments.Add("about:blank");
        }

        ChromeProcess? process = null;
        CdpConnection? connection = null;
        try
        {
            process = await ChromeProcess.StartAsync(
                executable, arguments, userDataDir, TimeSpan.FromMilliseconds(options.Timeout), cancellationToken, options.Env).ConfigureAwait(false);

            var transport = await WebSocketTransport.ConnectAsync(process.WebSocketUrl, cancellationToken).ConfigureAwait(false);
            connection = new CdpConnection(transport);

            var browser = new Browser(connection, process, ownsUserDataDir)
            {
                Proxy = options.Proxy,
                SlowMo = options.SlowMo ?? 0,
                Selectors = _owner.Selectors,
                Paths = new LaunchPaths(options.ArtifactsDir, options.DownloadsPath, options.TracesDir),
            };
            await browser.InitializeAsync(cancellationToken, persistent).ConfigureAwait(false);
            browser.RegisterSignals(options.HandleSIGINT, options.HandleSIGTERM, options.HandleSIGHUP);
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
            if (ownsUserDataDir)
            {
                ChromeProcess.DeleteProfile(userDataDir);
            }

            throw;
        }
    }

    // Keep Edge from migrating the fresh profile to a signed-in account and, on macOS, from re-registering itself.
    private const string EdgeDisabledFeatures = "msForceBrowserSigninMigration,msEdgeUpdateLaunchServicesPreferredVersion";

    /// <summary>Whether a default argument is left out by <see cref="BrowserTypeLaunchOptions.IgnoreDefaultArgs"/> or <see cref="BrowserTypeLaunchOptions.IgnoreAllDefaultArgs"/>. The flags the library needs to connect are never left out.</summary>
    private static bool IsIgnoredDefault(string argument, BrowserTypeLaunchOptions options)
    {
        if (argument.StartsWith("--remote-debugging-port=", StringComparison.Ordinal) || argument.StartsWith("--user-data-dir=", StringComparison.Ordinal))
        {
            return false;
        }

        return options.IgnoreAllDefaultArgs
            || (options.IgnoreDefaultArgs?.Any(name => argument == name || argument.StartsWith(name + "=", StringComparison.Ordinal)) ?? false);
    }

    /// <summary>Adds to --disable-features. Chromium honors only the last occurrence, so existing ones are merged.</summary>
    private static void DisableFeatures(List<string> arguments, string features)
    {
        const string prefix = "--disable-features=";
        var existing = arguments.LastOrDefault(a => a.StartsWith(prefix, StringComparison.Ordinal));
        arguments.RemoveAll(a => a.StartsWith(prefix, StringComparison.Ordinal));
        arguments.Add(existing is null ? prefix + features : $"{existing},{features}");
    }

    /// <summary>Builds the command line used to start the browser.</summary>
    internal static IReadOnlyList<string> BuildArguments(BrowserTypeLaunchOptions options, string userDataDir, bool edge = false)
    {
        var defaults = new List<string>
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
            // Pages that are not in front must keep rendering; otherwise animation frames stop and input takes seconds.
            "--disable-background-timer-throttling",
            "--disable-backgrounding-occluded-windows",
            "--disable-renderer-backgrounding",
        };
        var arguments = defaults.Where(argument => !IsIgnoredDefault(argument, options)).ToList();

        if (options.Headless)
        {
            arguments.Add("--headless");
        }

        if (!options.ChromiumSandbox)
        {
            arguments.Add("--no-sandbox");
        }

        if (options.Proxy is { } proxy)
        {
            arguments.Add($"--proxy-server={proxy.Server}");
            if (proxy.Bypass is { } bypass)
            {
                arguments.Add($"--proxy-bypass-list={bypass.Replace(',', ';')}");
            }
        }

        if (options.FakeMedia is { } media)
        {
            arguments.Add("--use-fake-device-for-media-stream");
            if (media.AutoAccept)
            {
                arguments.Add("--use-fake-ui-for-media-stream");
            }

            AddMediaFile("--use-file-for-fake-video-capture=", media.VideoPath);
            AddMediaFile("--use-file-for-fake-audio-capture=", media.AudioPath);
        }

        arguments.AddRange(options.Args);
        if (options.FakeMedia?.AudioPath is not null)
        {
            // The sandboxed audio service cannot read the file and would record silence.
            DisableFeatures(arguments, "AudioServiceSandbox");
        }

        if (edge)
        {
            DisableFeatures(arguments, EdgeDisabledFeatures);
        }

        return arguments;

        void AddMediaFile(string option, string? path)
        {
            if (path is not null)
            {
                // Chrome would silently fall back to nothing.
                if (!File.Exists(path))
                {
                    throw new FileNotFoundException($"The fake media file \"{path}\" does not exist.", path);
                }

                arguments.Add(option + Path.GetFullPath(path));
            }
        }
    }
}
