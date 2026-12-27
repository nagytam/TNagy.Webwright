using System.Diagnostics;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>
/// The recording of a page, a Motion JPEG AVI file. Its frame rate is <see cref="BrowserNewContextOptions.RecordVideoFps"/>, 25 by default. The file is complete once the page or
/// its context has closed. See <see cref="BrowserNewContextOptions.RecordVideoDir"/>.
/// </summary>
public sealed class Video
{
    
    private readonly EventQueue _queue = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly AviWriter _writer;
    private readonly TaskCompletionSource _firstFrame = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Exception? _failure;
    private int _closing;
    private readonly (int Width, int Height) _expectedFrame;

    // expected: the size the frames should have. The browser can send frames smaller than that before the page is
    // laid out, in one dimension or both, and the file takes its size from the first frame, so those are skipped.
    internal Video(string directory, (int Width, int Height)? expected = null, int framesPerSecond = 25)
    {
        Directory.CreateDirectory(directory);
        Path = System.IO.Path.GetFullPath(System.IO.Path.Combine(directory, Guid.NewGuid().ToString("N") + ".avi"));
        _writer = new AviWriter(Path, framesPerSecond);
        _expectedFrame = expected ?? (0, 0);
    }

    /// <summary>Where the recording is written.</summary>
    public string Path { get; }

    // The browser sends frames as it draws, so a page closed at once may have none.
    internal Task FirstFrame => _firstFrame.Task;

    /// <summary>Waits for the page to close, then returns where the recording is written.</summary>
    public async Task<string> PathAsync(CancellationToken cancellationToken = default)
    {
        await CompletedAsync(cancellationToken).ConfigureAwait(false);
        return Path;
    }

    /// <summary>Waits for the page to close, then copies the recording.</summary>
    public async Task SaveAsAsync(string path, CancellationToken cancellationToken = default)
    {
        await CompletedAsync(cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        File.Copy(Path, path, overwrite: true);
    }

    /// <summary>Waits for the page to close, then deletes the recording.</summary>
    public async Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        await CompletedAsync(cancellationToken).ConfigureAwait(false);
        File.Delete(Path);
    }

    internal void AddFrame(byte[] jpeg)
    {
        if (_expectedFrame.Width > 0 && _expectedFrame.Height > 0)
        {
            var (width, height) = AviWriter.JpegSize(jpeg);
            if (width > 0 && height > 0 && (width < _expectedFrame.Width || height < _expectedFrame.Height))
            {
                return;
            }
        }

        var time = _clock.Elapsed;
        if (Volatile.Read(ref _closing) == 0)
        {
            _queue.Post(() => Write(() => _writer.Add(jpeg, time)));
            _firstFrame.TrySetResult();
        }
    }

    /// <summary>Ends the recording. Safe to call more than once.</summary>
    internal Task FinishAsync()
    {
        if (Interlocked.Exchange(ref _closing, 1) == 0)
        {
            var end = _clock.Elapsed;
            _queue.Post(() =>
            {
                Write(() => _writer.Finish(end));
                _writer.Dispose();
                _finished.TrySetResult();
            });
        }

        return _finished.Task;
    }

    private async Task CompletedAsync(CancellationToken cancellationToken)
    {
        await _finished.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (_failure is { } failure)
        {
            throw new WebwrightException($"The video could not be written: {failure.Message}", failure);
        }
    }

    private void Write(Action write)
    {
        try
        {
            if (_failure is null)
            {
                write();
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            _failure = ex;
        }
    }
}
