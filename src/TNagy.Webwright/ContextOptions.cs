namespace TNagy.Webwright;

/// <summary>The CSS media type a page renders for.</summary>
public enum Media
{
    /// <summary>No emulation.</summary>
    NoOverride,
    /// <summary>The "screen" media type.</summary>
    Screen,
    /// <summary>The "print" media type.</summary>
    Print,
}

/// <summary>The value of the <c>prefers-color-scheme</c> media feature.</summary>
public enum ColorScheme
{
    /// <summary>No emulation.</summary>
    NoOverride,
    /// <summary><c>prefers-color-scheme: light</c>.</summary>
    Light,
    /// <summary><c>prefers-color-scheme: dark</c>.</summary>
    Dark,
    /// <summary>No preference.</summary>
    NoPreference,
}

/// <summary>The value of the <c>prefers-reduced-motion</c> media feature.</summary>
public enum ReducedMotion
{
    /// <summary>No emulation.</summary>
    NoOverride,
    /// <summary><c>prefers-reduced-motion: reduce</c>.</summary>
    Reduce,
    /// <summary>No preference.</summary>
    NoPreference,
}

/// <summary>The value of the <c>forced-colors</c> media feature.</summary>
public enum ForcedColors
{
    /// <summary>No emulation.</summary>
    NoOverride,
    /// <summary><c>forced-colors: active</c>, as in a high contrast mode.</summary>
    Active,
    /// <summary>Colors are not forced.</summary>
    None,
}

/// <summary>Changes for <see cref="Page.EmulateMediaAsync"/>. Properties left null keep their current value.</summary>
public sealed class EmulateMediaOptions
{
    /// <summary>The CSS media type to emulate. Null leaves it unchanged.</summary>
    public Media? Media { get; set; }

    /// <summary>The <c>prefers-color-scheme</c> media feature to emulate. Null leaves it unchanged.</summary>
    public ColorScheme? ColorScheme { get; set; }

    /// <summary>The <c>prefers-reduced-motion</c> media feature to emulate.</summary>
    public ReducedMotion? ReducedMotion { get; set; }

    /// <summary>The <c>forced-colors</c> media feature to emulate.</summary>
    public ForcedColors? ForcedColors { get; set; }
}

/// <summary>A position reported by <c>navigator.geolocation</c>. Pages also need the "geolocation" permission.</summary>
public sealed record Geolocation(double Latitude, double Longitude, double Accuracy = 0);

/// <summary>Credentials for HTTP authentication.</summary>
/// <param name="Username">The user name.</param>
/// <param name="Password">The password.</param>
/// <param name="Origin">When set, such as "https://example.com:8443", the credentials are sent to this origin only.</param>
/// <param name="Send">When to send the credentials: only after a 401 challenge (the default), or on every request to the origin.</param>
public sealed record HttpCredentials(string Username, string Password, string? Origin = null, HttpCredentialsSend Send = HttpCredentialsSend.Unauthorized);

/// <summary>An HTTP or SOCKS proxy.</summary>
public sealed class ProxySettings
{
    /// <summary>For example "http://proxy.example:3128" or "socks5://localhost:1080".</summary>
    public required string Server { get; set; }

    /// <summary>
    /// Comma-separated hosts that are reached directly, such as ".example.com, localhost". Chrome also bypasses
    /// the proxy for loopback addresses unless this contains "&lt;-loopback&gt;".
    /// </summary>
    public string? Bypass { get; set; }

    /// <summary>The user name.</summary>
    public string? Username { get; set; }

    /// <summary>The password.</summary>
    public string? Password { get; set; }
}

/// <summary>Options for creating a <see cref="BrowserContext"/>.</summary>
public class BrowserNewContextOptions
{
    /// <summary>Viewport for every page in the context. Defaults to 1280x720; null keeps the browser default.</summary>
    public ViewportSize? ViewportSize { get; set; } = new(1280, 720);

    /// <summary>The size of <c>window.screen</c>. Defaults to the viewport.</summary>
    public ViewportSize? ScreenSize { get; set; }

    /// <summary>Overrides the User-Agent header.</summary>
    public string? UserAgent { get; set; }

    /// <summary>Physical pixels per CSS pixel. Defaults to 1. Needs a viewport.</summary>
    public double? DeviceScaleFactor { get; set; }

    /// <summary>Emulates a mobile browser: the meta viewport tag is honoured and scrollbars overlay. Needs a viewport.</summary>
    public bool IsMobile { get; set; }

    /// <summary>Makes pages see a touch screen.</summary>
    public bool HasTouch { get; set; }

    /// <summary>Locale such as "de-DE", used by <c>Intl</c>, <c>navigator.language</c> and the Accept-Language header.</summary>
    public string? Locale { get; set; }

    /// <summary>IANA time zone such as "Europe/Berlin".</summary>
    public string? TimezoneId { get; set; }

    /// <summary>
    /// Defaults to light, so that results do not depend on the theme of the machine. Use
    /// <see cref="Webwright.ColorScheme.NoOverride"/> to follow the system.
    /// </summary>
    public ColorScheme ColorScheme { get; set; } = ColorScheme.Light;

    /// <summary>The <c>prefers-reduced-motion</c> media feature to emulate.</summary>
    public ReducedMotion ReducedMotion { get; set; }

    /// <summary>The <c>forced-colors</c> media feature to emulate.</summary>
    public ForcedColors ForcedColors { get; set; }

    /// <summary>The CSS media type to emulate. Null leaves it unchanged.</summary>
    public Media Media { get; set; }

    /// <summary>Headers sent with every request of the context.</summary>
    public IReadOnlyDictionary<string, string>? ExtraHttpHeaders { get; set; }

    /// <summary>Answers HTTP authentication challenges.</summary>
    public HttpCredentials? HttpCredentials { get; set; }

    /// <summary>Credentials for several origins. Used after <see cref="HttpCredentials"/> when that does not match.</summary>
    public IReadOnlyList<HttpCredentials>? HttpCredentialsList { get; set; }

    /// <summary>Ignores Content-Security-Policy in every page of the context.</summary>
    public bool BypassCSP { get; set; }

    /// <summary>Whether service workers run. <see cref="ServiceWorkerPolicy.Block"/> stops them.</summary>
    public ServiceWorkerPolicy ServiceWorkers { get; set; } = ServiceWorkerPolicy.Allow;

    /// <summary>The <c>prefers-contrast</c> media feature; null leaves it alone.</summary>
    public Contrast? Contrast { get; set; }

    /// <summary>Records the context's network to a HAR file from the start until the context closes.</summary>
    public RecordHarOptions? RecordHar { get; set; }

    /// <summary>Sends the context's traffic through a proxy.</summary>
    public ProxySettings? Proxy { get; set; }

    /// <summary>Loads pages with invalid certificates. Scripts of service workers are still checked.</summary>
    public bool IgnoreHttpsErrors { get; set; }

    /// <summary>
    /// Relative URLs given to navigation, routing, waiting for requests and URL assertions are resolved against this.
    /// </summary>
    public string? BaseUrl { get; set; }

    /// <summary>Set to false to stop pages from running their scripts. Evaluation by the library still works.</summary>
    public bool JavaScriptEnabled { get; set; } = true;

    /// <summary>Permissions granted to every origin, such as "geolocation" or "notifications".</summary>
    public IReadOnlyList<string>? Permissions { get; set; }

    /// <summary>The position pages are told. Reading it also needs the "geolocation" permission.</summary>
    public Geolocation? Geolocation { get; set; }

    /// <summary>Emulates a lost network connection.</summary>
    public bool Offline { get; set; }

    /// <summary>Cookies and storage the context starts with. See <see cref="BrowserContext.StorageStateAsync"/>.</summary>
    public StorageState? StorageState { get; set; }

    /// <summary>A file written by <see cref="BrowserContext.StorageStateAsync"/> to start from.</summary>
    public string? StorageStatePath { get; set; }

    /// <summary>When set, the context's requests are recorded and written to this HAR file when it closes.</summary>
    public string? RecordHarPath { get; set; }

    /// <summary>
    /// Saves the files pages download, see <see cref="Page.Download"/>. Defaults to true; when false, downloads are
    /// refused and report a failure.
    /// </summary>
    public bool AcceptDownloads { get; set; } = true;

    /// <summary>When set, every page is recorded to an AVI file in this directory. See <see cref="Page.Video"/>.</summary>
    public string? RecordVideoDir { get; set; }

    /// <summary>
    /// The box video frames are scaled into, keeping the page's proportions. Defaults to 800x800.
    /// </summary>
    public ViewportSize? RecordVideoSize { get; set; }

    /// <summary>Frames per second of the recorded videos. Defaults to 25.</summary>
    public int? RecordVideoFps { get; set; }

    /// <summary>
    /// When true (the default), a page method that takes a selector and acts on one element, such as <see cref="Page.ClickAsync"/>,
    /// fails when several elements match, as locators do. When false, it acts on the first match. Playwright defaults to
    /// false; this library keeps true so that existing code behaves as before.
    /// </summary>
    public bool StrictSelectors { get; set; } = true;

    /// <summary>
    /// Client certificates for TLS authentication. This library cannot give Chrome a client certificate, so setting any
    /// throws <see cref="NotSupportedException"/>.
    /// </summary>
    public IReadOnlyList<ClientCertificate>? ClientCertificates { get; set; }

    internal BrowserNewContextOptions Clone() => (BrowserNewContextOptions)MemberwiseClone();
}

/// <summary>Options for <see cref="BrowserType.LaunchPersistentContextAsync"/>.</summary>
public sealed class BrowserTypeLaunchPersistentContextOptions : BrowserNewContextOptions
{
    /// <summary>Environment variables the browser sees. When set, it replaces the inherited environment, as in Playwright.</summary>
    public IReadOnlyDictionary<string, string>? Env { get; set; }

    /// <summary>Default arguments to leave out, by flag name such as "--mute-audio". The library's own flags stay.</summary>
    public IReadOnlyList<string>? IgnoreDefaultArgs { get; set; }

    /// <summary>Leave out every default argument. Only what the library needs to connect, and <see cref="Args"/>, remain.</summary>
    public bool IgnoreAllDefaultArgs { get; set; }

    /// <summary>Where artifacts (traces, downloads, HAR files) are saved. Kept after the browser closes. A temporary directory when null.</summary>
    public string? ArtifactsDir { get; set; }

    /// <summary>Where accepted downloads are saved. Kept after the context closes. Defaults to <see cref="ArtifactsDir"/>, or a temporary directory.</summary>
    public string? DownloadsPath { get; set; }

    /// <summary>Where traces are saved. A relative path given to a trace stop method is resolved against it. Defaults to <see cref="ArtifactsDir"/>.</summary>
    public string? TracesDir { get; set; }

    /// <summary>Close the browser when the process receives Ctrl-C (SIGINT). Defaults to true.</summary>
    public bool HandleSIGINT { get; set; } = true;

    /// <summary>Close the browser when the process receives SIGTERM. Defaults to true.</summary>
    public bool HandleSIGTERM { get; set; } = true;

    /// <summary>Close the browser when the process receives SIGHUP. Defaults to true.</summary>
    public bool HandleSIGHUP { get; set; } = true;

    /// <summary>Run without a visible window. Defaults to true.</summary>
    public bool Headless { get; set; } = true;

    /// <inheritdoc cref="BrowserTypeLaunchOptions.ExecutablePath"/>
    public string? ExecutablePath { get; set; }

    /// <inheritdoc cref="BrowserTypeLaunchOptions.Channel"/>
    public string? Channel { get; set; }

    /// <inheritdoc cref="BrowserTypeLaunchOptions.FakeMedia"/>
    public FakeMediaOptions? FakeMedia { get; set; }

    /// <summary>Extra command-line switches passed to the browser.</summary>
    public IList<string> Args { get; } = new List<string>();

    /// <summary>Maximum time in milliseconds to wait for the browser to start. Defaults to 30 seconds.</summary>
    public double Timeout { get; set; } = 30_000;

    /// <summary>Waits this many milliseconds after each locator action, see <see cref="BrowserTypeLaunchOptions.SlowMo"/>.</summary>
    public double? SlowMo { get; set; }

    /// <summary>Keep the Chromium sandbox enabled. Set to false when running as root in a container.</summary>
    public bool ChromiumSandbox { get; set; } = true;

    /// <summary>
    /// Directories of unpacked extensions to load. Their ids are in <see cref="BrowserContext.ExtensionIds"/>.
    /// </summary>
    public IList<string> Extensions { get; } = new List<string>();
}

/// <summary>Options for <see cref="BrowserType.ConnectOverCDPAsync"/>.</summary>
public sealed class ConnectOverCDPOptions
{
    /// <summary>Maximum time in milliseconds to connect and attach to the open pages. Defaults to 30 seconds.</summary>
    public double Timeout { get; set; } = 30_000;

    /// <summary>
    /// Takes over the downloads of the browser's default context so that they are reported as
    /// <see cref="Page.Download"/>. Off by default, because the user's own downloads in that browser would then go to
    /// a temporary directory too. Contexts created with <see cref="Browser.NewContextAsync"/> are not affected.
    /// </summary>
    public bool AcceptDownloads { get; set; }

    /// <summary>Headers sent when connecting.</summary>
    public IReadOnlyDictionary<string, string>? Headers { get; set; }
}
