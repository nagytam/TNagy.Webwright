namespace TNagy.Webwright;

public sealed partial class Page
{
    /// <summary>Waits until the page reaches <paramref name="state"/>. Same as <see cref="WaitForLoadStateAsync(WaitUntilState, double?, CancellationToken)"/>.</summary>
    public Task WaitForLoadStateAsync(LoadState state, double? timeout = null, CancellationToken cancellationToken = default) =>
        WaitForLoadStateAsync(
            state switch
            {
                LoadState.DOMContentLoaded => WaitUntilState.DOMContentLoaded,
                LoadState.NetworkIdle => WaitUntilState.NetworkIdle,
                _ => WaitUntilState.Load,
            },
            timeout,
            cancellationToken);
}
