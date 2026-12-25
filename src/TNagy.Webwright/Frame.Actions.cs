namespace TNagy.Webwright;

public sealed partial class Frame
{
    /// <summary>Waits the given number of milliseconds. See <see cref="Page.WaitForTimeoutAsync"/>.</summary>
    public Task WaitForTimeoutAsync(double timeout, CancellationToken cancellationToken = default) =>
        Task.Delay(TimeSpan.FromMilliseconds(timeout), cancellationToken);
}
