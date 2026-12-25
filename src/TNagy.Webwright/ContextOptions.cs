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
public sealed record HttpCredentials(string Username, string Password, string? Origin = null);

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

    internal BrowserNewContextOptions Clone() => (BrowserNewContextOptions)MemberwiseClone();
}

/// <summary>Options for <see cref="BrowserType.LaunchPersistentContextAsync"/>.</summary>
public sealed class BrowserTypeLaunchPersistentContextOptions : BrowserNewContextOptions
{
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
