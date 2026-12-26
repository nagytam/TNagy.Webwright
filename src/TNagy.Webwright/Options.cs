using System.Text.RegularExpressions;

namespace TNagy.Webwright;

/// <summary>Mouse buttons.</summary>
public enum MouseButton
{
    /// <summary>The primary button.</summary>
    Left,
    /// <summary>The wheel button.</summary>
    Middle,
    /// <summary>The secondary button.</summary>
    Right,
}

/// <summary>Keyboard modifier bit flags, as used by the Chrome DevTools Protocol.</summary>
[Flags]
public enum KeyModifiers
{
    /// <summary>No modifier key.</summary>
    None = 0,
    /// <summary>The Alt key.</summary>
    Alt = 1,
    /// <summary>The Control key.</summary>
    Control = 2,
    /// <summary>The Command or Windows key.</summary>
    Meta = 4,
    /// <summary>The Shift key.</summary>
    Shift = 8,
}

/// <summary>Lifecycle point a navigation waits for before returning.</summary>
public enum WaitUntilState
{
    /// <summary>Return as soon as the new document has been committed.</summary>
    Commit,
    /// <summary>Wait for DOMContentLoaded.</summary>
    DOMContentLoaded,
    /// <summary>Wait for the load event (default).</summary>
    Load,
    /// <summary>Wait until the page has been quiet for a while.</summary>
    NetworkIdle,
}

/// <summary>The state a locator must reach for <see cref="Locator.WaitForAsync"/> to return.</summary>
public enum WaitForState
{
    /// <summary>Present in the DOM.</summary>
    Attached,
    /// <summary>Removed from the DOM.</summary>
    Detached,
    /// <summary>Present and rendered.</summary>
    Visible,
    /// <summary>Not rendered, or not present.</summary>
    Hidden,
}

/// <summary>A viewport size in CSS pixels.</summary>
public sealed record ViewportSize(int Width, int Height);

/// <summary>Options for <see cref="BrowserType.LaunchAsync"/>.</summary>
public sealed class BrowserTypeLaunchOptions
{
    /// <summary>Run without a visible window. Defaults to true.</summary>
    public bool Headless { get; set; } = true;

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

    /// <summary>Path to the Chrome/Chromium executable. When null, the library searches well-known locations and WEBWRIGHT_CHROME.</summary>
    public string? ExecutablePath { get; set; }

    /// <summary>
    /// Which installed browser to use: "chrome", "msedge", "msedge-beta", "msedge-dev" or "msedge-canary".
    /// When null, Chrome or Chromium is preferred and other Chromium-based browsers are the fallback.
    /// Ignored when <see cref="ExecutablePath"/> is set.
    /// </summary>
    public string? Channel { get; set; }

    /// <summary>
    /// Proxy for the whole browser. A context with its own <see cref="BrowserNewContextOptions.Proxy"/> uses that instead.
    /// </summary>
    public ProxySettings? Proxy { get; set; }

    /// <summary>
    /// Replaces the cameras and microphones with fake ones, so that <c>getUserMedia</c> works without hardware and
    /// without showing the machine's own devices to pages.
    /// </summary>
    public FakeMediaOptions? FakeMedia { get; set; }

    /// <summary>Extra command-line switches passed to the browser.</summary>
    public IList<string> Args { get; } = new List<string>();

    /// <summary>Maximum time in milliseconds to wait for the browser to start. Defaults to 30 seconds.</summary>
    public double Timeout { get; set; } = 30_000;

    /// <summary>
    /// Waits this many milliseconds after each locator action (click, fill, check and so on), so a run can be watched.
    /// Calls made on <see cref="Keyboard"/> and <see cref="Mouse"/> directly are not slowed.
    /// </summary>
    public double? SlowMo { get; set; }

    /// <summary>Keep the Chromium sandbox enabled. Set to false when running as root in a container.</summary>
    public bool ChromiumSandbox { get; set; } = true;
}

/// <summary>Fake camera and microphone, see <see cref="BrowserTypeLaunchOptions.FakeMedia"/>.</summary>
public sealed class FakeMediaOptions
{
    /// <summary>A .y4m or .mjpeg file the camera plays in a loop. Null shows Chrome's test pattern.</summary>
    public string? VideoPath { get; set; }

    /// <summary>
    /// A .wav file the microphone plays in a loop. Null gives Chrome's test beep. Reading it turns off the sandbox
    /// of the browser's audio service.
    /// </summary>
    public string? AudioPath { get; set; }

    /// <summary>
    /// Allow pages to use the fake devices without a permission prompt. Set to false to control access with
    /// <see cref="BrowserContext.GrantPermissionsAsync"/> ("camera", "microphone").
    /// </summary>
    public bool AutoAccept { get; set; } = true;
}

/// <summary>Base options for element actions.</summary>
public class ActionOptions
{
    /// <summary>Maximum time in milliseconds to wait for the action to become possible. Null uses the page default.</summary>
    public double? Timeout { get; set; }

    /// <summary>Skip actionability checks (visibility, enabled state, hit testing).</summary>
    public bool Force { get; set; }

    /// <summary>Whether the element is scrolled into view first. Auto by default. Applies to pointer actions.</summary>
    public ScrollMode Scroll { get; set; } = ScrollMode.Auto;
}

/// <summary>Options for <see cref="Locator.ClickAsync"/> and <see cref="Page.ClickAsync"/>.</summary>
public sealed class ClickOptions : ActionOptions
{
    /// <summary>The mouse button. Left by default.</summary>
    public MouseButton Button { get; set; } = MouseButton.Left;

    /// <summary>1 for a click, 2 for a double click.</summary>
    public int ClickCount { get; set; } = 1;

    /// <summary>Milliseconds the button is held down before it is released. Zero for an instant click.</summary>
    public double Delay { get; set; }

    /// <summary>Modifier keys held during the click.</summary>
    public ModifierKeys Modifiers { get; set; } = KeyModifiers.None;

    /// <summary>Where to click, relative to the top left corner of the element's padding box. Defaults to the center.</summary>
    public Position? Position { get; set; }

    /// <summary>Wait until the element is actionable, but do not click it.</summary>
    public bool Trial { get; set; }
}

/// <summary>A point relative to an element, in CSS pixels.</summary>
public sealed record Position(double X, double Y);

/// <summary>Options for <see cref="Locator.DragToAsync"/> and <see cref="Page.DragAndDropAsync"/>.</summary>
public sealed class DragOptions : ActionOptions
{
    /// <summary>Where to press on the source element. Defaults to the center.</summary>
    public Position? SourcePosition { get; set; }

    /// <summary>Where to drop on the target element. Defaults to the center.</summary>
    public Position? TargetPosition { get; set; }

    /// <summary>Number of mouse move events between the source and the target.</summary>
    public int Steps { get; set; } = 1;

    /// <summary>Wait until both elements are actionable, but do not drag.</summary>
    public bool Trial { get; set; }
}

/// <summary>Options for typing.</summary>
public sealed class TypeOptions : ActionOptions
{
    /// <summary>Delay in milliseconds between key presses.</summary>
    public double Delay { get; set; }
}

/// <summary>Options for <see cref="Page.GotoAsync"/>, reload and history navigation.</summary>
public sealed class GotoOptions
{
    /// <summary>How far loading must get. The load event by default.</summary>
    public WaitUntilState WaitUntil { get; set; } = WaitUntilState.Load;

    /// <summary>Milliseconds; null uses the default timeout.</summary>
    public double? Timeout { get; set; }
}

/// <summary>Options for <see cref="Locator.WaitForAsync"/> and <see cref="Page.WaitForSelectorAsync"/>.</summary>
public sealed class WaitForOptions
{
    /// <summary>What to wait for. Visible by default.</summary>
    public SelectorState State { get; set; } = WaitForState.Visible;

    /// <summary>Milliseconds; null uses the default timeout.</summary>
    public double? Timeout { get; set; }
}

/// <summary>Options for <see cref="Page.WaitForFunctionAsync"/>.</summary>
public sealed class WaitForFunctionOptions
{
    /// <summary>Milliseconds; null uses the default timeout.</summary>
    public double? Timeout { get; set; }

    /// <summary>Milliseconds between evaluations.</summary>
    public double PollingInterval { get; set; } = 100;
}

/// <summary>The image format of a screenshot.</summary>
public enum ScreenshotType
{
    /// <summary>PNG, lossless.</summary>
    Png,
    /// <summary>JPEG.</summary>
    Jpeg,
}

/// <summary>What happens to CSS animations and transitions during a screenshot.</summary>
public enum ScreenshotAnimations
{
    /// <summary>They keep running.</summary>
    Allow,
    /// <summary>Finite ones are finished; infinite ones are rewound and restarted afterwards.</summary>
    Disabled,
}

/// <summary>Options for screenshots.</summary>
public sealed class ScreenshotOptions
{
    /// <summary>Capture the whole scrollable page instead of the viewport.</summary>
    public bool FullPage { get; set; }

    /// <summary>When set, the image is also written to this path.</summary>
    public string? Path { get; set; }

    /// <summary>PNG or JPEG. Null takes it from the extension of <see cref="Path"/>, else PNG.</summary>
    public ScreenshotType? Type { get; set; }

    /// <summary>JPEG quality from 0 to 100. Defaults to 80.</summary>
    public int? Quality { get; set; }

    /// <summary>The area to capture, relative to the viewport, or to the document with <see cref="FullPage"/>.</summary>
    public BoundingBox? Clip { get; set; }

    /// <summary>Elements to paint over with <see cref="MaskColor"/>.</summary>
    public IReadOnlyList<Locator>? Mask { get; set; }

    /// <summary>A CSS color. Defaults to magenta.</summary>
    public string MaskColor { get; set; } = "#FF00FF";

    /// <summary>Leaves the default white background transparent. PNG only.</summary>
    public bool OmitBackground { get; set; }

    /// <summary>Whether animations run during the capture.</summary>
    public ScreenshotAnimations Animations { get; set; }

    /// <summary>Maximum time in milliseconds. Null uses the page default.</summary>
    public double? Timeout { get; set; }
}

/// <summary>Page margins of a PDF, as lengths such as "1cm", "0.5in", "10mm" or "20px".</summary>
public sealed record PdfMargin(string? Top = null, string? Right = null, string? Bottom = null, string? Left = null);

/// <summary>Options for <see cref="Page.PdfAsync"/>.</summary>
public sealed class PdfOptions
{
    /// <summary>When set, the PDF is also written to this path.</summary>
    public string? Path { get; set; }

    /// <summary>Paper format such as "A4" or "Letter". Takes precedence over <see cref="Width"/> and <see cref="Height"/>.</summary>
    public string? Format { get; set; }

    /// <summary>Paper width as a length; Letter by default.</summary>
    public string? Width { get; set; }

    /// <summary>Paper height as a length.</summary>
    public string? Height { get; set; }

    /// <summary>Page margins. Null keeps the browser's own.</summary>
    public PdfMargin? Margin { get; set; }

    /// <summary>Print in landscape orientation.</summary>
    public bool Landscape { get; set; }

    /// <summary>Print background colors and images.</summary>
    public bool PrintBackground { get; set; }

    /// <summary>From 0.1 to 2.</summary>
    public double Scale { get; set; } = 1;

    /// <summary>Such as "1-5, 8". All pages when null.</summary>
    public string? PageRanges { get; set; }

    /// <summary>Print the header and footer.</summary>
    public bool DisplayHeaderFooter { get; set; }

    /// <summary>HTML for the header. Elements with class date, title, url, pageNumber or totalPages are filled in.</summary>
    public string? HeaderTemplate { get; set; }

    /// <inheritdoc cref="HeaderTemplate"/>
    public string? FooterTemplate { get; set; }

    /// <summary>Lets the CSS <c>@page</c> size win over the paper size given here.</summary>
    public bool PreferCssPageSize { get; set; }

    /// <summary>Produces a tagged (accessible) PDF.</summary>
    public bool Tagged { get; set; }

    /// <summary>Adds a document outline made from the headings.</summary>
    public bool Outline { get; set; }
}

/// <summary>Conditions for <see cref="Locator.Filter"/>. Every condition that is set must hold.</summary>
public sealed class FilterOptions
{
    /// <summary>Text the element must contain (case-insensitive substring).</summary>
    public string? HasText { get; set; }

    /// <summary>Expression the element's normalized text must match.</summary>
    public Regex? HasTextRegex { get; set; }

    /// <summary>Text the element must not contain.</summary>
    public string? HasNotText { get; set; }

    /// <summary>Expression the element's normalized text must not match.</summary>
    public Regex? HasNotTextRegex { get; set; }

    /// <summary>A locator that must match something inside the element.</summary>
    public Locator? Has { get; set; }

    /// <summary>A locator that must match nothing inside the element.</summary>
    public Locator? HasNot { get; set; }

    /// <summary>When true, only visible elements match; when false, only hidden ones.</summary>
    public bool? Visible { get; set; }
}

/// <summary>Options for <see cref="Locator"/> role queries.</summary>
public sealed class GetByRoleOptions
{
    /// <summary>Accessible name to match (substring by default).</summary>
    public string? Name { get; set; }

    /// <summary>Require an exact, case-sensitive match of <see cref="Name"/>.</summary>
    public bool Exact { get; set; }

    /// <summary>Expression the accessible name must match. Takes precedence over <see cref="Name"/>.</summary>
    public Regex? NameRegex { get; set; }

    /// <summary>Also match elements hidden from assistive technology (display: none, visibility: hidden, aria-hidden).</summary>
    public bool IncludeHidden { get; set; }

    /// <summary>Only elements whose checked state (checkbox, radio, aria-checked) is this.</summary>
    public bool? Checked { get; set; }

    /// <summary>Only elements that are disabled (true) or enabled (false).</summary>
    public bool? Disabled { get; set; }

    /// <summary>Only elements whose aria-expanded (or open details) is this.</summary>
    public bool? Expanded { get; set; }

    /// <summary>Only headings of this level (aria-level, or h1 to h6).</summary>
    public int? Level { get; set; }

    /// <summary>Only elements whose aria-pressed is this.</summary>
    public bool? Pressed { get; set; }

    /// <summary>Only elements whose aria-selected (or option selection) is this.</summary>
    public bool? Selected { get; set; }
}

/// <summary>A bounding box in CSS pixels, relative to the viewport.</summary>
public sealed record BoundingBox(double X, double Y, double Width, double Height);

/// <summary>A browser cookie. Set <see cref="Url"/> or <see cref="Domain"/> when adding cookies.</summary>
public sealed class Cookie
{
    /// <summary>The cookie's name.</summary>
    public required string Name { get; set; }

    /// <summary>The cookie's value.</summary>
    public required string Value { get; set; }

    /// <summary>Set this, or <see cref="Domain"/> and <see cref="Path"/>, when adding a cookie.</summary>
    public string? Url { get; set; }

    /// <summary>A leading dot includes subdomains; without it the cookie is for that host only.</summary>
    public string? Domain { get; set; }

    /// <summary>The URL path the cookie is limited to.</summary>
    public string? Path { get; set; }

    /// <summary>Expiry as seconds since the Unix epoch. -1 or null for session cookies.</summary>
    public double? Expires { get; set; }

    /// <summary>Hidden from scripts of the page.</summary>
    public bool? HttpOnly { get; set; }

    /// <summary>Sent over HTTPS only.</summary>
    public bool? Secure { get; set; }

    /// <summary>"Strict", "Lax" or "None".</summary>
    public string? SameSite { get; set; }
}

/// <summary>A message written to the page's console by <c>console.log</c> and friends.</summary>
public sealed record ConsoleMessage(string Type, string Text)
{
    /// <summary>Where the call was made, when the browser reports it.</summary>
    public ConsoleLocation? Location { get; init; }

    /// <summary>When the call was made, in UTC.</summary>
    public DateTime Timestamp { get; init; }

    /// <summary>The page that logged the message; null for a worker.</summary>
    public Page? Page { get; init; }

    /// <summary>The arguments of the call, as handles. They keep their values alive until disposed.</summary>
    public IReadOnlyList<JSHandle> Args { get; init; } = [];

    /// <summary>The worker that logged the message, or null when a page did.</summary>
    public Worker? Worker { get; init; }
}

/// <summary>Where a console call was made in the page's scripts.</summary>
public sealed record ConsoleLocation(string Url, int LineNumber, int ColumnNumber);
