using System.Collections.Concurrent;
using System.Diagnostics;

namespace TNagy.Webwright.Internal;

/// <summary>A running browser process and the DevTools endpoint it exposes.</summary>
internal sealed class ChromeProcess : IDisposable
{
    private const string Marker = "DevTools listening on ";
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _recentOutput;

    private ChromeProcess(Process process, Uri webSocketUrl, string userDataDir, ConcurrentQueue<string> recentOutput)
    {
        _process = process;
        WebSocketUrl = webSocketUrl;
        UserDataDir = userDataDir;
        _recentOutput = recentOutput;
    }

    public Uri WebSocketUrl { get; }

    public string UserDataDir { get; }

    public static async Task<ChromeProcess> StartAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string userDataDir,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        if (environment is not null)
        {
            startInfo.Environment.Clear();
            foreach (var (name, value) in environment)
            {
                startInfo.Environment[name] = value;
            }
        }
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var recentOutput = new ConcurrentQueue<string>();
        var endpoint = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };

        void OnLine(string? line)
        {
            if (line is null)
            {
                return;
            }

            recentOutput.Enqueue(line);
            while (recentOutput.Count > 30)
            {
                recentOutput.TryDequeue(out _);
            }

            var index = line.IndexOf(Marker, StringComparison.Ordinal);
            if (index >= 0 && Uri.TryCreate(line[(index + Marker.Length)..].Trim(), UriKind.Absolute, out var uri))
            {
                endpoint.TrySetResult(uri);
            }
        }

        process.OutputDataReceived += (_, e) => OnLine(e.Data);
        process.ErrorDataReceived += (_, e) => OnLine(e.Data);
        process.Exited += (_, _) => endpoint.TrySetException(new BrowserLaunchException(
            $"The browser exited before it exposed a DevTools endpoint. Recent output:\n{Describe(recentOutput)}"));

        if (!process.Start())
        {
            process.Dispose();
            throw new BrowserLaunchException($"Could not start \"{executable}\".");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeout);
            var uri = await endpoint.Task.WaitAsync(cts.Token).ConfigureAwait(false);
            return new ChromeProcess(process, uri, userDataDir, recentOutput);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            KillAndDispose(process);
            throw new BrowserLaunchException(
                $"Timed out after {timeout.TotalMilliseconds:0}ms waiting for the browser to start. Recent output:\n{Describe(recentOutput)}");
        }
        catch
        {
            KillAndDispose(process);
            throw;
        }
    }

    // Waits, so that a profile directory is no longer being written when the caller deletes it.
    private static void KillAndDispose(Process process)
    {
        Kill(process);
        process.WaitForExit(5000);
        process.Dispose();
    }

    /// <summary>Waits for the process to exit on its own, killing it after <paramref name="timeout"/>.</summary>
    public async Task ShutdownAsync(TimeSpan timeout)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeout);
            await _process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Kill(_process);
        }
    }

    public void Dispose() => KillAndDispose(_process);

    /// <summary>Deletes a profile directory the library made. Best effort: files can stay locked for a moment.</summary>
    public static void DeleteProfile(string directory)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }

                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
    }

    /// <summary>Kills the browser now. Used by the signal handlers, which must not wait.</summary>
    internal void KillNow() => Kill(_process);

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Access denied or already gone.
        }
    }

    private static string Describe(ConcurrentQueue<string> lines) =>
        lines.IsEmpty ? "(no output)" : string.Join(Environment.NewLine, lines);
}
