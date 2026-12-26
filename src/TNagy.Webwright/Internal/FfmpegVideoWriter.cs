using System.Diagnostics;

namespace TNagy.Webwright.Internal;

/// <summary>
/// Writes JPEG frames to a .webm or .mp4 file by piping them to ffmpeg. ffmpeg is found through the WEBWRIGHT_FFMPEG
/// environment variable, or on the PATH.
/// </summary>
internal sealed class FfmpegVideoWriter : IAsyncDisposable
{
    private readonly Process _process;
    private readonly Task<string> _stderr;
    private bool _finished;

    private FfmpegVideoWriter(Process process)
    {
        _process = process;
        _stderr = process.StandardError.ReadToEndAsync();
    }

    /// <summary>Starts ffmpeg writing to <paramref name="path"/>. Throws before starting anything when the format or ffmpeg is unavailable.</summary>
    public static FfmpegVideoWriter Start(string path, int framesPerSecond)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (framesPerSecond <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(framesPerSecond), "The frame rate must be positive.");
        }

        var codec = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".webm" => new[] { "-c:v", "libvpx-vp9", "-b:v", "1M" },
            ".mp4" => new[] { "-c:v", "libx264", "-pix_fmt", "yuv420p" },
            var other => throw new NotSupportedException($"A screencast video must end in .webm or .mp4, not \"{other}\"."),
        };

        var ffmpeg = FindFfmpeg()
            ?? throw new NotSupportedException("Writing a screencast video needs ffmpeg. Install it, or set WEBWRIGHT_FFMPEG to its path.");

        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "-y", "-loglevel", "error", "-f", "image2pipe", "-framerate", framesPerSecond.ToString(), "-i", "-", "-an" }.Concat(codec).Append(path))
        {
            startInfo.ArgumentList.Add(argument);
        }

        var process = Process.Start(startInfo)
            ?? throw new WebwrightException("ffmpeg could not be started.");
        return new FfmpegVideoWriter(process);
    }

    /// <summary>Appends one JPEG frame.</summary>
    public async Task WriteAsync(byte[] jpeg, CancellationToken cancellationToken = default)
    {
        if (_finished)
        {
            return;
        }

        try
        {
            await _process.StandardInput.BaseStream.WriteAsync(jpeg, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException) when (_process.HasExited)
        {
            throw new WebwrightException("ffmpeg stopped while writing the screencast: " + await _stderr.ConfigureAwait(false));
        }
    }

    /// <summary>Closes the input, waits for ffmpeg to finish the file, and throws when it failed.</summary>
    public async Task CompleteAsync()
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        _process.StandardInput.Close();
        await _process.WaitForExitAsync().ConfigureAwait(false);
        var error = await _stderr.ConfigureAwait(false);
        if (_process.ExitCode != 0)
        {
            throw new WebwrightException($"ffmpeg failed to write the screencast (exit {_process.ExitCode}): {error.Trim()}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_finished)
        {
            try
            {
                await CompleteAsync().ConfigureAwait(false);
            }
            catch (WebwrightException)
            {
                // Disposing must not throw over a failure the caller has not seen; the file is incomplete.
            }
        }

        _process.Dispose();
    }

    private static string? FindFfmpeg()
    {
        var configured = Environment.GetEnvironmentVariable("WEBWRIGHT_FFMPEG");
        if (!string.IsNullOrEmpty(configured))
        {
            return File.Exists(configured) ? configured : null;
        }

        var names = OperatingSystem.IsWindows() ? new[] { "ffmpeg.exe" } : new[] { "ffmpeg" };
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var directory in directories)
        {
            foreach (var name in names)
            {
                var candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
