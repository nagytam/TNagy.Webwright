namespace TNagy.Webwright;

/// <summary>Touch input: taps, pinch zoom and scrolling, sent as touch input rather than mouse input.</summary>
public sealed class Touchscreen
{
    private readonly Page _page;

    internal Touchscreen(Page page) => _page = page;

    /// <summary>Turns touch emulation on or off so that pages see touch capabilities.</summary>
    public Task EnableAsync(bool enabled = true, int maxTouchPoints = 5, CancellationToken cancellationToken = default) =>
        _page.SetTouchEmulationAsync(enabled ? maxTouchPoints : 0, cancellationToken);

    /// <summary>Taps a viewport point. The page receives touch events followed by a click.</summary>
    public async Task TapAsync(double x, double y, CancellationToken cancellationToken = default)
    {
        // Raw touch events: Chrome's synthesized gestures produce no click or scroll on some platforms (headless Linux).
        var start = TouchAsync("touchStart", [new { x, y }], cancellationToken);
        var end = TouchAsync("touchEnd", [], CancellationToken.None);
        await Task.WhenAll(start, end).ConfigureAwait(false);
    }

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

    /// <summary>
    /// Drags a finger from (x, y) so that the page scrolls by about the given distances: the browser spends the first
    /// few pixels deciding that the touch is a scroll.
    /// </summary>
    public async Task ScrollAsync(double x, double y, double deltaX, double deltaY, CancellationToken cancellationToken = default)
    {
        const double stepLength = 25;
        var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(deltaX), Math.Abs(deltaY)) / stepLength));
        await TouchAsync("touchStart", [new { x, y }], cancellationToken).ConfigureAwait(false);
        var lifted = false;
        try
        {
            for (var step = 1; step <= steps; step++)
            {
                await TouchAsync("touchMove", [new { x = x - (deltaX * step / steps), y = y - (deltaY * step / steps) }], cancellationToken).ConfigureAwait(false);
            }

            // The finger rests before it lifts, or the page would carry on scrolling.
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
            await TouchAsync("touchMove", [new { x = x - deltaX, y = y - deltaY }], cancellationToken).ConfigureAwait(false);
            await TouchAsync("touchEnd", [], cancellationToken).ConfigureAwait(false);
            lifted = true;
        }
        finally
        {
            if (!lifted)
            {
                await TouchAsync("touchCancel", [], CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private Task TouchAsync(string type, object[] touchPoints, CancellationToken cancellationToken) =>
        _page.Session.SendAsync("Input.dispatchTouchEvent", new { type, touchPoints }, cancellationToken);
}
