using System.Text.Json;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>Sends mouse input at viewport coordinates.</summary>
public sealed class Mouse : IMouse
{
    private readonly Page _page;
    private double _x;
    private double _y;
    private int _buttons;
    private JsonElement? _dragData; // Set while a native HTML5 drag is in progress.

    internal Mouse(Page page) => _page = page;

    /// <summary>Moves the pointer to the given viewport coordinates.</summary>
    public Task MoveAsync(double x, double y, CancellationToken cancellationToken = default) =>
        MoveAsync(x, y, 1, cancellationToken);

    /// <summary>Moves the pointer in a straight line, sending <paramref name="steps"/> intermediate move events.</summary>
    public async Task MoveAsync(double x, double y, int steps, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(steps, 1);
        var (fromX, fromY) = (_x, _y);
        for (var step = 1; step <= steps; step++)
        {
            _x = fromX + (x - fromX) * step / steps;
            _y = fromY + (y - fromY) * step / steps;
            if (_dragData is not null)
            {
                await DispatchDragAsync("dragOver", cancellationToken).ConfigureAwait(false);
            }
            else if ((_buttons & ButtonMask(MouseButton.Left)) != 0)
            {
                await MoveAndDetectDragAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await Dispatch("mouseMoved", MouseButton.Left, _buttons, 0, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Presses a button at the current pointer position.</summary>
    public async Task DownAsync(MouseButton button = MouseButton.Left, int clickCount = 1, CancellationToken cancellationToken = default)
    {
        _buttons |= ButtonMask(button);
        await Dispatch("mousePressed", button, _buttons, clickCount, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Releases a button at the current pointer position.</summary>
    public async Task UpAsync(MouseButton button = MouseButton.Left, int clickCount = 1, CancellationToken cancellationToken = default)
    {
        _buttons &= ~ButtonMask(button);
        if (button == MouseButton.Left && _dragData is not null)
        {
            // A native drag ends with a drop instead of a mouse release.
            await DispatchDragAsync("drop", cancellationToken).ConfigureAwait(false);
            _dragData = null;
            return;
        }

        await Dispatch("mouseReleased", button, _buttons, clickCount, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Double-clicks at a point. The <see cref="ClickOptions.ClickCount"/> of <paramref name="options"/> is set to 2.</summary>
    public Task DblClickAsync(double x, double y, ClickOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ClickOptions();
        options.ClickCount = 2;
        return ClickAsync(x, y, options, cancellationToken);
    }

    /// <summary>Moves to a point and clicks it (use <see cref="ClickOptions.ClickCount"/> = 2 for a double click).</summary>
    public async Task ClickAsync(double x, double y, ClickOptions? options = null, CancellationToken cancellationToken = default)
    {
        var wasOpen = !_page.IsClosed;
        try
        {
            await ClickInputAsync(x, y, options, cancellationToken).ConfigureAwait(false);
        }
        catch (TargetClosedException) when (wasOpen && _page.IsClosed)
        {
            // The click itself closed the page (for example a button that calls window.close()). Input that was
            // still in flight when the page closed has nothing left to reach, so the click has succeeded.
        }
    }

    private async Task ClickInputAsync(double x, double y, ClickOptions? options, CancellationToken cancellationToken)
    {
        options ??= new ClickOptions();
        if (_buttons != 0 || IsDragging)
        {
            // Moving with a button held may start or continue a drag, which takes several steps.
            await MoveAsync(x, y, cancellationToken).ConfigureAwait(false);
            if (options.Delay > 0)
            {
                await ButtonsWithDelayAsync(options, cancellationToken).ConfigureAwait(false);
                return;
            }

            await Task.WhenAll(Buttons(options, cancellationToken)).ConfigureAwait(false);
            return;
        }

        // The browser answers each input event after the next frame, so the events are sent together: it handles
        // them in order, and the whole click takes one frame instead of one for each event.
        _x = x;
        _y = y;
        var move = Dispatch("mouseMoved", MouseButton.Left, 0, 0, cancellationToken);
        if (options.Delay > 0)
        {
            await move.ConfigureAwait(false);
            await ButtonsWithDelayAsync(options, cancellationToken).ConfigureAwait(false);
            return;
        }

        await Task.WhenAll([move, .. Buttons(options, cancellationToken)]).ConfigureAwait(false);
    }

    // Holds each press for the delay before releasing it, so that handlers can see the button down.
    private async Task ButtonsWithDelayAsync(ClickOptions options, CancellationToken cancellationToken)
    {
        for (var count = 1; count <= options.ClickCount; count++)
        {
            await Dispatch("mousePressed", options.Button, ButtonMask(options.Button), count, cancellationToken, options.Modifiers.Value).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromMilliseconds(options.Delay), cancellationToken).ConfigureAwait(false);
            await Dispatch("mouseReleased", options.Button, 0, count, cancellationToken, options.Modifiers.Value).ConfigureAwait(false);
        }
    }

    private List<Task> Buttons(ClickOptions options, CancellationToken cancellationToken)
    {
        var sent = new List<Task>();
        for (var count = 1; count <= options.ClickCount; count++)
        {
            sent.Add(Dispatch("mousePressed", options.Button, ButtonMask(options.Button), count, cancellationToken, options.Modifiers.Value));
            sent.Add(Dispatch("mouseReleased", options.Button, 0, count, cancellationToken, options.Modifiers.Value));
        }

        return sent;
    }

    /// <summary>Scrolls the page with the mouse wheel at the current pointer position.</summary>
    public Task WheelAsync(double deltaX, double deltaY, CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync(
            "Input.dispatchMouseEvent",
            new
            {
                type = "mouseWheel",
                x = _x,
                y = _y,
                deltaX,
                deltaY,
                modifiers = (int)_page.Keyboard.Modifiers,
            },
            cancellationToken);

    internal bool IsDragging => _dragData is not null;

    /// <summary>Cancels a native drag, if one is in progress.</summary>
    internal async Task CancelDragAsync(CancellationToken cancellationToken)
    {
        if (_dragData is null)
        {
            return;
        }

        await DispatchDragAsync("dragCancel", cancellationToken).ConfigureAwait(false);
        _dragData = null;
        _buttons &= ~ButtonMask(MouseButton.Left);
    }

    /// <summary>Cleans up after a drag that failed half way, without dropping.</summary>
    internal async Task AbortDragAsync()
    {
        try
        {
            if (IsDragging)
            {
                await CancelDragAsync(CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                await UpAsync().ConfigureAwait(false);
            }
        }
        catch (WebwrightException)
        {
            // The page is gone; the original failure is what matters.
        }
    }

    /// <summary>
    /// Moves with the left button held. If that starts a native drag, Chrome hands the drag data to us
    /// and the rest of the gesture is sent as drag events.
    /// </summary>
    private async Task MoveAndDetectDragAsync(CancellationToken cancellationToken)
    {
        var intercepted = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnEvent(string method, JsonElement parameters)
        {
            if (method == "Input.dragIntercepted")
            {
                intercepted.TrySetResult(parameters.GetProperty("data").Clone());
            }
        }

        _page.Session.EventReceived += OnEvent;
        try
        {
            // The drag can start in any frame.
            var frames = _page.Frames;
            foreach (var frame in frames)
            {
                await InFrameAsync(frame, "window.__webwright?.armDrag()", cancellationToken).ConfigureAwait(false);
            }

            await _page.Session.SendAsync("Input.setInterceptDrags", new { enabled = true }, cancellationToken).ConfigureAwait(false);
            try
            {
                await Dispatch("mouseMoved", MouseButton.Left, _buttons, 0, cancellationToken).ConfigureAwait(false);
                if (await DragStartedAsync(frames, cancellationToken).ConfigureAwait(false) || intercepted.Task.IsCompleted)
                {
                    _dragData = await intercepted.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                await _page.Session.SendAsync("Input.setInterceptDrags", new { enabled = false }, CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            _page.Session.EventReceived -= OnEvent;
        }

        if (_dragData is not null)
        {
            await DispatchDragAsync("dragEnter", cancellationToken).ConfigureAwait(false);
            await DispatchDragAsync("dragOver", cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<bool> DragStartedAsync(IReadOnlyList<Frame> frames, CancellationToken cancellationToken)
    {
        var started = false;
        foreach (var frame in frames)
        {
            // Every frame is asked, so that each removes its listeners.
            started |= await InFrameAsync(frame, "window.__webwright?.dragStarted?.() ?? false", cancellationToken).ConfigureAwait(false);
        }

        return started;
    }

    private static async Task<bool> InFrameAsync(Frame frame, string expression, CancellationToken cancellationToken)
    {
        try
        {
            var result = await frame.EvaluateRemoteAsync(expression, returnByValue: true, cancellationToken).ConfigureAwait(false);
            return result.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.True;
        }
        catch (CdpException)
        {
            // The frame navigated or has no document yet, so there is no drag to follow in it.
            return false;
        }
    }

    private Task DispatchDragAsync(string type, CancellationToken cancellationToken) =>
        _page.Session.SendAsync(
            "Input.dispatchDragEvent",
            new { type, x = _x, y = _y, data = _dragData, modifiers = (int)_page.Keyboard.Modifiers },
            cancellationToken);

    private Task Dispatch(string type, MouseButton button, int buttons, int clickCount, CancellationToken cancellationToken, KeyModifiers? extraModifiers = null) =>
        _page.Session.SendAsync(
            "Input.dispatchMouseEvent",
            new
            {
                type,
                x = _x,
                y = _y,
                button = type == "mouseMoved" && buttons == 0 ? "none" : ButtonName(button),
                buttons,
                clickCount,
                modifiers = (int)(_page.Keyboard.Modifiers | (extraModifiers ?? KeyModifiers.None)),
            },
            cancellationToken);

    private static string ButtonName(MouseButton button) => button switch
    {
        MouseButton.Left => "left",
        MouseButton.Middle => "middle",
        MouseButton.Right => "right",
        _ => "left",
    };

    private static int ButtonMask(MouseButton button) => button switch
    {
        MouseButton.Left => 1,
        MouseButton.Right => 2,
        MouseButton.Middle => 4,
        _ => 1,
    };
}
