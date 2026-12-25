using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Downloads.</summary>
public sealed partial class Page
{
    /// <summary>
    /// Raised when the page starts a download. A download started by a link that opens a new tab is raised on the
    /// opener as well.
    /// </summary>
    public event EventHandler<Download>? Download;

    /// <summary>Waits for the next download. Call it before the action that starts it.</summary>
    public Task<Download> WaitForDownloadAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        DownloadWaiter(null, timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and returns the download it starts.</summary>
    public Task<Download> RunAndWaitForDownloadAsync(Func<Task> action, double? timeout = null, CancellationToken cancellationToken = default) =>
        DownloadWaiter(action, timeout, cancellationToken);

    private Task<Download> DownloadWaiter(Func<Task>? action, double? timeout, CancellationToken cancellationToken) =>
        EventWaiter.WaitEventAsync<Download>(
            h => Download += h, h => Download -= h, action, timeout ?? DefaultTimeout, "waiting for a download", cancellationToken);

    internal void RaiseDownload(Download download)
    {
        // A tab that only downloads never commits a document.
        var opener = _firstNavigation.Task.IsCompleted ? null : Opener;
        _firstNavigation.TrySetResult();
        Post(Download, download);
        opener?.Post(opener.Download, download);
    }
}
