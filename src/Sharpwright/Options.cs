namespace Sharpwright;

/// <summary>Mouse buttons.</summary>
public enum MouseButton
{
    Left,
    Middle,
    Right,
}

/// <summary>Keyboard modifier bit flags, as used by the Chrome DevTools Protocol.</summary>
[Flags]
public enum KeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Meta = 4,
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

    /// <summary>Path to the Chrome/Chromium executable. When null, the library searches well-known locations and SHARPWRIGHT_CHROME.</summary>
    public string? ExecutablePath { get; set; }

    /// <summary>Extra command-line switches passed to the browser.</summary>
    public IList<string> Args { get; } = new List<string>();

    /// <summary>Maximum time in milliseconds to wait for the browser to start. Defaults to 30 seconds.</summary>
    public double Timeout { get; set; } = 30_000;

    /// <summary>Keep the Chromium sandbox enabled. Set to false when running as root in a container.</summary>
    public bool ChromiumSandbox { get; set; } = true;
}

/// <summary>Options for creating a <see cref="BrowserContext"/>.</summary>
public sealed class BrowserNewContextOptions
{
    /// <summary>Viewport for every page in the context. Defaults to 1280x720; null keeps the browser default.</summary>
    public ViewportSize? ViewportSize { get; set; } = new(1280, 720);

    /// <summary>Overrides the User-Agent header.</summary>
    public string? UserAgent { get; set; }
}

/// <summary>Base options for element actions.</summary>
public class ActionOptions
{
    /// <summary>Maximum time in milliseconds to wait for the action to become possible. Null uses the page default.</summary>
    public double? Timeout { get; set; }

    /// <summary>Skip actionability checks (visibility, enabled state, hit testing).</summary>
    public bool Force { get; set; }
}

/// <summary>Options for <see cref="Locator.ClickAsync"/> and <see cref="Page.ClickAsync"/>.</summary>
public sealed class ClickOptions : ActionOptions
{
    public MouseButton Button { get; set; } = MouseButton.Left;

    /// <summary>1 for a click, 2 for a double click.</summary>
    public int ClickCount { get; set; } = 1;

    /// <summary>Modifier keys held during the click.</summary>
    public KeyModifiers Modifiers { get; set; } = KeyModifiers.None;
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
    public WaitUntilState WaitUntil { get; set; } = WaitUntilState.Load;

    public double? Timeout { get; set; }
}

/// <summary>Options for <see cref="Locator.WaitForAsync"/> and <see cref="Page.WaitForSelectorAsync"/>.</summary>
public sealed class WaitForOptions
{
    public WaitForState State { get; set; } = WaitForState.Visible;

    public double? Timeout { get; set; }
}

/// <summary>Options for <see cref="Page.WaitForFunctionAsync"/>.</summary>
public sealed class WaitForFunctionOptions
{
    public double? Timeout { get; set; }

    /// <summary>Milliseconds between evaluations.</summary>
    public double PollingInterval { get; set; } = 100;
}

/// <summary>Options for screenshots.</summary>
public sealed class ScreenshotOptions
{
    /// <summary>Capture the whole scrollable page instead of the viewport.</summary>
    public bool FullPage { get; set; }

    /// <summary>When set, the PNG is also written to this path.</summary>
    public string? Path { get; set; }
}

/// <summary>Narrows a locator to elements that contain the given text.</summary>
public sealed class FilterOptions
{
    public string? HasText { get; set; }
}

/// <summary>Options for <see cref="Locator"/> role queries.</summary>
public sealed class GetByRoleOptions
{
    /// <summary>Accessible name to match (substring by default).</summary>
    public string? Name { get; set; }

    /// <summary>Require an exact, case-sensitive match of <see cref="Name"/>.</summary>
    public bool Exact { get; set; }
}

/// <summary>A bounding box in CSS pixels, relative to the viewport.</summary>
public sealed record BoundingBox(double X, double Y, double Width, double Height);

/// <summary>A browser cookie. Set <see cref="Url"/> or <see cref="Domain"/> when adding cookies.</summary>
public sealed class Cookie
{
    public required string Name { get; set; }

    public required string Value { get; set; }

    public string? Url { get; set; }

    public string? Domain { get; set; }

    public string? Path { get; set; }

    /// <summary>Expiry as seconds since the Unix epoch. -1 or null for session cookies.</summary>
    public double? Expires { get; set; }

    public bool? HttpOnly { get; set; }

    public bool? Secure { get; set; }

    /// <summary>"Strict", "Lax" or "None".</summary>
    public string? SameSite { get; set; }
}

/// <summary>A message written to the page's console by <c>console.log</c> and friends.</summary>
public sealed record ConsoleMessage(string Type, string Text);
