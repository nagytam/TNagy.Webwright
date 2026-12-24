namespace Sharpwright;

/// <summary>Sends mouse input at viewport coordinates.</summary>
public sealed class Mouse
{
    private readonly Page _page;
    private double _x;
    private double _y;
    private int _buttons;

    internal Mouse(Page page) => _page = page;

    /// <summary>Moves the pointer to the given viewport coordinates.</summary>
    public Task MoveAsync(double x, double y, CancellationToken cancellationToken = default)
    {
        _x = x;
        _y = y;
        return Dispatch("mouseMoved", MouseButton.Left, _buttons, 0, cancellationToken);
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
        await Dispatch("mouseReleased", button, _buttons, clickCount, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Moves to a point and clicks it (use <see cref="ClickOptions.ClickCount"/> = 2 for a double click).</summary>
    public async Task ClickAsync(double x, double y, ClickOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ClickOptions();
        await MoveAsync(x, y, cancellationToken).ConfigureAwait(false);
        for (var count = 1; count <= options.ClickCount; count++)
        {
            await Dispatch("mousePressed", options.Button, ButtonMask(options.Button), count, cancellationToken, options.Modifiers).ConfigureAwait(false);
            await Dispatch("mouseReleased", options.Button, 0, count, cancellationToken, options.Modifiers).ConfigureAwait(false);
        }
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

    private Task Dispatch(string type, MouseButton button, int buttons, int clickCount, CancellationToken cancellationToken, KeyModifiers? extraModifiers = null) =>
        _page.Session.SendAsync(
            "Input.dispatchMouseEvent",
            new
            {
                type,
                x = _x,
                y = _y,
                button = type == "mouseMoved" ? "none" : ButtonName(button),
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
