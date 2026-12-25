namespace TNagy.Webwright;

/// <summary>Sends mouse input at viewport coordinates.</summary>
public interface IMouse
{
    /// <summary>Moves the pointer to the given viewport coordinates.</summary>
    Task MoveAsync(double x, double y, CancellationToken cancellationToken = default);

    /// <summary>Moves the pointer in a straight line, sending <paramref name="steps"/> intermediate move events.</summary>
    Task MoveAsync(double x, double y, int steps, CancellationToken cancellationToken = default);

    /// <summary>Presses a button at the current pointer position.</summary>
    Task DownAsync(MouseButton button = MouseButton.Left, int clickCount = 1, CancellationToken cancellationToken = default);

    /// <summary>Releases a button at the current pointer position.</summary>
    Task UpAsync(MouseButton button = MouseButton.Left, int clickCount = 1, CancellationToken cancellationToken = default);

    /// <summary>Moves to a point and clicks it.</summary>
    Task ClickAsync(double x, double y, ClickOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Scrolls the wheel by the given amounts.</summary>
    Task WheelAsync(double deltaX, double deltaY, CancellationToken cancellationToken = default);
}
