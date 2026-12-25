namespace TNagy.Webwright;

/// <summary>The entry point: the browser types the library can drive. Use it through this interface to keep app code
/// independent of the concrete classes, and to substitute fakes in tests.</summary>
public interface IPlaywright : IAsyncDisposable
{
    /// <summary>The Chromium browser type.</summary>
    IBrowserType Chromium { get; }

    /// <summary>Makes HTTP requests without a browser.</summary>
    ApiRequest ApiRequest { get; }

    /// <summary>Context options for common phones, tablets and desktops: <c>playwright.Devices["iPhone 13"]</c>.</summary>
    DeviceDescriptors Devices { get; }
}
