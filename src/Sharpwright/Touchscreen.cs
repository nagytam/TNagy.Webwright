namespace Sharpwright;

/// <summary>Touch input: taps, pinch zoom and scroll gestures, sent as touch events rather than mouse events.</summary>
public sealed class Touchscreen
{
    private readonly Page _page;

    internal Touchscreen(Page page) => _page = page;

    /// <summary>Turns touch emulation on or off so that pages see touch capabilities.</summary>
    public Task EnableAsync(bool enabled = true, int maxTouchPoints = 5, CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync(
            "Emulation.setTouchEmulationEnabled",
            new { enabled, maxTouchPoints = enabled ? maxTouchPoints : 0 },
            cancellationToken);

    /// <summary>Taps a viewport point.</summary>
    public Task TapAsync(double x, double y, CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync(
            "Input.synthesizeTapGesture",
            new { x, y, tapCount = 1, gestureSourceType = "touch" },
            cancellationToken);

    /// <summary>Pinch-zooms around a point. Scale above 1 zooms in, below 1 zooms out.</summary>
    public Task PinchAsync(double x, double y, double scale, CancellationToken cancellationToken = default)
    {
        if (scale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), "The scale must be positive.");
        }

        return _page.Session.SendAsync(
            "Input.synthesizePinchGesture",
            new { x, y, scaleFactor = scale, relativeSpeed = 800, gestureSourceType = "touch" },
            cancellationToken);
    }

    /// <summary>Drags a finger from (x, y) by the given distances, scrolling the page.</summary>
    public Task ScrollAsync(double x, double y, double deltaX, double deltaY, CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync(
            "Input.synthesizeScrollGesture",
            new { x, y, xDistance = -deltaX, yDistance = -deltaY, speed = 800, preventFling = true, gestureSourceType = "touch" },
            cancellationToken);
}
