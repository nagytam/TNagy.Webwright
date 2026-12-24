using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>
/// A file the page downloads. The browser saves it to a temporary directory that is deleted when the context
/// closes: use <see cref="SaveAsAsync"/> to keep it.
/// </summary>
public sealed class Download
{
    private readonly TaskCompletionSource<string?> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string _file;

    internal Download(Page page, string guid, string url, string suggestedFilename, string file)
    {
        Page = page;
        Guid = guid;
        Url = url;
        SuggestedFilename = suggestedFilename;
        _file = file;
    }

    public Page Page { get; }

    public string Url { get; }

    /// <summary>The file name the server or the page proposes.</summary>
    public string SuggestedFilename { get; }

    internal string Guid { get; }

    /// <summary>Waits for the download to end. Null when it succeeded, else why it failed.</summary>
    public Task<string?> FailureAsync(CancellationToken cancellationToken = default) => _done.Task.WaitAsync(cancellationToken);

    /// <summary>
    /// Waits for the download and returns the path of the temporary file, whose name is random. Only a browser on
    /// this machine has a path that can be read.
    /// </summary>
    public async Task<string> PathAsync(CancellationToken cancellationToken = default)
    {
        if (await FailureAsync(cancellationToken).ConfigureAwait(false) is { } failure)
        {
            throw new WebwrightException($"The download of \"{Url}\" failed: {failure}.");
        }

        return File.Exists(_file)
            ? _file
            : throw new WebwrightException("The downloaded file is not there. It was deleted, or the browser runs on another machine.");
    }

    /// <summary>Waits for the download and copies the file, creating directories as needed.</summary>
    public async Task SaveAsAsync(string path, CancellationToken cancellationToken = default)
    {
        var source = await PathAsync(cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        File.Copy(source, path, overwrite: true);
    }

    /// <summary>Waits for the download and opens the file for reading.</summary>
    public async Task<Stream> CreateReadStreamAsync(CancellationToken cancellationToken = default) =>
        File.OpenRead(await PathAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>Stops a download in progress; a finished one is not affected.</summary>
    public async Task CancelAsync(CancellationToken cancellationToken = default)
    {
        if (_done.Task.IsCompleted)
        {
            return;
        }

        try
        {
            await Page.Session.Connection.SendAsync(
                "Browser.cancelDownload", new { guid = Guid, browserContextId = Page.Context.Id }, null, cancellationToken).ConfigureAwait(false);
        }
        catch (CdpException)
        {
            // It has just ended.
        }

        await _done.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Waits for the download to end and deletes the temporary file.</summary>
    public async Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        await FailureAsync(cancellationToken).ConfigureAwait(false);
        File.Delete(_file);
    }

    internal void Complete(string? failure) => _done.TrySetResult(failure);
}
