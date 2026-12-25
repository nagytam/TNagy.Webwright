namespace TNagy.Webwright;

/// <summary>Base class for all errors raised by TNagy.Webwright.</summary>
public class WebwrightException : Exception
{
    /// <summary>Creates the exception.</summary>
    public WebwrightException(string message) : base(message) { }

    /// <summary>Creates the exception.</summary>
    public WebwrightException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>An operation did not complete within its timeout. Derives from <see cref="TimeoutException"/>, as Playwright's does.</summary>
public sealed class WebwrightTimeoutException : TimeoutException
{
    /// <summary>Creates the exception.</summary>
    public WebwrightTimeoutException(string message) : base(message) { }

    /// <summary>Creates the exception.</summary>
    public WebwrightTimeoutException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>No usable Chrome or Chromium executable could be located.</summary>
public sealed class BrowserNotFoundException : WebwrightException
{
    /// <summary>Creates the exception.</summary>
    public BrowserNotFoundException(string message) : base(message) { }
}

/// <summary>The browser process started but did not expose a DevTools endpoint, or exited early.</summary>
public sealed class BrowserLaunchException : WebwrightException
{
    /// <summary>Creates the exception.</summary>
    public BrowserLaunchException(string message) : base(message) { }
}

/// <summary>The browser returned an error for a Chrome DevTools Protocol command.</summary>
public sealed class CdpException : WebwrightException
{
    /// <summary>Creates the exception for a protocol command the browser refused.</summary>
    public CdpException(string method, string message) : base($"{method} failed: {message}")
    {
        Method = method;
    }

    /// <summary>The protocol method that failed, e.g. <c>Input.dispatchMouseEvent</c>.</summary>
    public string Method { get; }
}

/// <summary>The browser, page, context or connection was closed before an operation completed.</summary>
public sealed class TargetClosedException : WebwrightException
{
    /// <summary>Creates the exception.</summary>
    public TargetClosedException(string message) : base(message) { }
}

/// <summary>A locator that must identify exactly one element matched more than one.</summary>
public sealed class StrictModeViolationException : WebwrightException
{
    /// <summary>Creates the exception.</summary>
    public StrictModeViolationException(string message) : base(message) { }
}

/// <summary>JavaScript executed in the page threw an exception.</summary>
public sealed class EvaluationException : WebwrightException
{
    /// <summary>Creates the exception.</summary>
    public EvaluationException(string message) : base(message) { }
}

/// <summary>Navigation failed, for example because the server could not be reached.</summary>
public sealed class NavigationException : WebwrightException
{
    /// <summary>Creates the exception.</summary>
    public NavigationException(string message) : base(message) { }
}
