namespace TNagy.Webwright;

/// <summary>The entry point: the browser types the library can drive. Use it through this interface to keep app code
/// independent of the concrete classes, and to substitute fakes in tests.</summary>
public interface IPlaywright : IAsyncDisposable
{
    /// <summary>The Chromium browser type.</summary>
    IBrowserType Chromium { get; }
}
