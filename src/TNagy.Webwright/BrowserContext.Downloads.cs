using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Downloads and video recordings of the context.</summary>
public sealed partial class BrowserContext
{
    // Both guarded by _pages.
    private readonly List<Download> _downloads = new();
    private readonly List<Video> _videos = new();
    private string? _downloadDirectory;
    private bool _ownsDownloadDirectory;

    /// <summary>Raised when a page of the context starts a download.</summary>
    public event EventHandler<Download>? Download;

    internal string? DownloadDirectory => _downloadDirectory;

    /// <summary>Whether the library told the browser where this context's downloads go.</summary>
    internal bool HandlesDownloads { get; private set; }

    internal async Task ConfigureDownloadsAsync(CancellationToken cancellationToken)
    {
        if (_options.AcceptDownloads)
        {
            var paths = Browser.Paths;
            if ((paths.DownloadsPath ?? paths.ArtifactsDir) is { } chosen)
            {
                _downloadDirectory = Path.GetFullPath(chosen);
                Directory.CreateDirectory(_downloadDirectory);
                _ownsDownloadDirectory = false;
            }
            else
            {
                _downloadDirectory = Directory.CreateTempSubdirectory("webwright-downloads-").FullName;
                _ownsDownloadDirectory = true;
            }
        }

        HandlesDownloads = true;
        await Browser.Connection.SendAsync(
            "Browser.setDownloadBehavior",
            new
            {
                behavior = _options.AcceptDownloads ? "allowAndName" : "deny",
                browserContextId = Id,
                downloadPath = _downloadDirectory,
                eventsEnabled = true,
            },
            null,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Records a download if it comes from a page of this context.</summary>
    internal Download? StartDownload(string frameId, string guid, string url, string suggestedFilename)
    {
        if (!HandlesDownloads)
        {
            return null;
        }

        var page = AttachedPages().FirstOrDefault(p => p.TargetId == frameId || p.FindFrame(frameId) is not null);
        if (page is null)
        {
            return null;
        }

        var file = _downloadDirectory is null ? string.Empty : Path.Combine(_downloadDirectory, guid);
        var download = new Download(page, guid, url, suggestedFilename, file);
        lock (_pages)
        {
            _downloads.Add(download);
        }

        page.RaiseDownload(download);
        _ = Task.Run(() => EventWaiter.RaiseEvent(Download, this, download));
        return download;
    }

    internal void AddVideo(Video video)
    {
        lock (_pages)
        {
            _videos.Add(video);
        }
    }

    /// <summary>Waits until the recordings of closed pages are complete files.</summary>
    internal Task FinishVideosAsync()
    {
        Video[] videos;
        lock (_pages)
        {
            videos = _videos.ToArray();
        }

        return Task.WhenAll(videos.Select(v => v.FinishAsync()));
    }

    private void CloseDownloads()
    {
        Download[] downloads;
        string? directory;
        bool owned;
        lock (_pages)
        {
            downloads = _downloads.ToArray();
            _downloads.Clear();
            directory = _downloadDirectory;
            owned = _ownsDownloadDirectory;
            _downloadDirectory = null;
        }

        foreach (var download in downloads)
        {
            download.Complete("the context was closed");
        }

        try
        {
            if (owned && directory is not null && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A temporary directory the browser still holds.
        }
    }
}
