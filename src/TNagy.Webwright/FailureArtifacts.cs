using System.Text;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>
/// What a failing assertion saves. Set one on <see cref="Assertions.FailureArtifacts"/>; the files are listed in
/// <see cref="AssertionException.Attachments"/>.
/// </summary>
public sealed class FailureArtifactOptions
{
    /// <summary>The folder the files are written to. A relative path is relative to the current directory.</summary>
    public string Directory { get; init; } = "webwright-failures";

    /// <summary>Save a PNG screenshot of the page as it is when the assertion fails.</summary>
    public bool Screenshot { get; init; } = true;

    /// <summary>
    /// Save the trace recorded so far as an HTML file. Needs tracing to be running, which starts it with
    /// <see cref="ContextTracing.StartAsync"/>; without it nothing is saved. The trace is written without stopping the recording.
    /// </summary>
    public bool Trace { get; init; } = true;

    /// <summary>
    /// Save the requests the page has made so far as a HAR file. The page keeps its last 200 requests, so older ones are
    /// not included.
    /// </summary>
    public bool Har { get; init; } = true;
}

/// <summary>Writes the files of <see cref="FailureArtifactOptions"/>. It never hides the assertion failure it was called for.</summary>
internal static class FailureCapture
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static int _sequence;

    public static async Task CaptureAsync(Page page, AssertionException failure, FailureArtifactOptions options)
    {
        try
        {
            var directory = Path.GetFullPath(options.Directory);
            System.IO.Directory.CreateDirectory(directory);
            var stem = Path.Combine(directory, $"{Slug(failure.Message)}-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Interlocked.Increment(ref _sequence)}");

            if (options.Screenshot)
            {
                await SaveScreenshotAsync(page, stem + ".png", failure).ConfigureAwait(false);
            }

            if (options.Trace && page.Context.Tracing.Session is { } session)
            {
                var path = stem + ".trace.html";
                await File.WriteAllTextAsync(path, TraceViewer.Render(session.ToDocument())).ConfigureAwait(false);
                failure.Attach(path);
            }

            if (options.Har)
            {
                await SaveHarAsync(page, stem + ".har", failure).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Saving artifacts is best effort: the assertion failure is the error the user needs to see.
            failure.Attach($"(artifact capture failed: {ex.Message})");
        }
    }

    private static async Task SaveScreenshotAsync(Page page, string path, AssertionException failure)
    {
        using var timeout = new CancellationTokenSource(Limit);
        var response = await page.Session.SendAsync("Page.captureScreenshot", new { format = "png" }, timeout.Token).ConfigureAwait(false);
        var data = response.GetProperty("data").GetString() ?? string.Empty;
        await File.WriteAllBytesAsync(path, Convert.FromBase64String(data)).ConfigureAwait(false);
        failure.Attach(path);
    }

    private static async Task SaveHarAsync(Page page, string path, AssertionException failure)
    {
        using var timeout = new CancellationTokenSource(Limit);
        var requests = await page.RequestsAsync(timeout.Token).ConfigureAwait(false);
        var recorder = new HarRecorder(path, new HarRecordOptions(), page.Context.Browser.Version);
        foreach (var request in requests)
        {
            recorder.Add(request);
        }

        await recorder.SaveAsync(timeout.Token).ConfigureAwait(false);
        failure.Attach(path);
    }

    /// <summary>A file-name fragment from the first line of the message: letters and digits, at most 60 characters.</summary>
    internal static string Slug(string message)
    {
        var firstLine = message.Split('\n', 2)[0];
        var builder = new StringBuilder();
        foreach (var ch in firstLine)
        {
            if (builder.Length >= 60)
            {
                break;
            }

            var safe = char.IsAsciiLetterOrDigit(ch);
            if (!safe && (builder.Length == 0 || builder[^1] == '-'))
            {
                continue;
            }

            builder.Append(safe ? ch : '-');
        }

        var slug = builder.ToString().Trim('-');
        return slug.Length == 0 ? "assertion" : slug;
    }
}
