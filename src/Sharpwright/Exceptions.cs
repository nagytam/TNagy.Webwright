namespace Sharpwright;

/// <summary>Base class for all errors raised by Sharpwright.</summary>
public class SharpwrightException : Exception
{
    public SharpwrightException(string message) : base(message) { }

    public SharpwrightException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>An operation did not complete within its timeout.</summary>
public sealed class SharpwrightTimeoutException : SharpwrightException
{
    public SharpwrightTimeoutException(string message) : base(message) { }
}

/// <summary>No usable Chrome or Chromium executable could be located.</summary>
public sealed class BrowserNotFoundException : SharpwrightException
{
    public BrowserNotFoundException(string message) : base(message) { }
}

/// <summary>The browser process started but did not expose a DevTools endpoint, or exited early.</summary>
public sealed class BrowserLaunchException : SharpwrightException
{
    public BrowserLaunchException(string message) : base(message) { }
}

/// <summary>The browser returned an error for a Chrome DevTools Protocol command.</summary>
public sealed class CdpException : SharpwrightException
{
    public CdpException(string method, string message) : base($"{method} failed: {message}")
    {
        Method = method;
    }

    /// <summary>The protocol method that failed, e.g. <c>Input.dispatchMouseEvent</c>.</summary>
    public string Method { get; }
}

/// <summary>The browser, page, context or connection was closed before an operation completed.</summary>
public sealed class TargetClosedException : SharpwrightException
{
    public TargetClosedException(string message) : base(message) { }
}

/// <summary>A locator that must identify exactly one element matched more than one.</summary>
public sealed class StrictModeViolationException : SharpwrightException
{
    public StrictModeViolationException(string message) : base(message) { }
}

/// <summary>JavaScript executed in the page threw an exception.</summary>
public sealed class EvaluationException : SharpwrightException
{
    public EvaluationException(string message) : base(message) { }
}

/// <summary>Navigation failed, for example because the server could not be reached.</summary>
public sealed class NavigationException : SharpwrightException
{
    public NavigationException(string message) : base(message) { }
}
