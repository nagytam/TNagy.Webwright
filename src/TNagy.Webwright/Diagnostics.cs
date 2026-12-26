using System.Text;
using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Options for <see cref="Tracing.StartAsync"/>.</summary>
public sealed class TracingOptions
{
    /// <summary>Trace categories. Defaults cover timeline, script execution and rendering.</summary>
    public IList<string> Categories { get; } = new List<string>
    {
        "devtools.timeline",
        "v8.execute",
        "disabled-by-default-devtools.timeline",
    };
}

/// <summary>Records a raw Chrome trace (the JSON format that chrome://tracing and Perfetto open).</summary>
public sealed class Tracing
{
    private readonly Page _page;
    private TaskCompletionSource<string>? _completion;

    internal Tracing(Page page)
    {
        _page = page;
        page.Session.EventReceived += OnEvent;
    }

    public bool IsRecording { get; private set; }

    /// <summary>Starts a trace chunk. Chunks and groups record the whole context, through <see cref="BrowserContext.Tracing"/>.</summary>
    public Task StartChunkAsync(ContextTracingOptions? options = null, CancellationToken cancellationToken = default) =>
        _page.Context.Tracing.StartChunkAsync(options, cancellationToken);

    /// <summary>Ends the trace chunk and writes it to <paramref name="path"/>, as <see cref="ContextTracing.StopChunkAsync"/> does.</summary>
    public Task StopChunkAsync(string? path = null, CancellationToken cancellationToken = default) =>
        _page.Context.Tracing.StopChunkAsync(path, cancellationToken);

    /// <summary>Opens a named group in the context's trace; dispose the result to close it.</summary>
    public Task<IAsyncDisposable> GroupAsync(string name, TracingGroupOptions? options = null, CancellationToken cancellationToken = default) =>
        _page.Context.Tracing.GroupAsync(name, options, cancellationToken);

    /// <summary>Closes the innermost group of the context's trace.</summary>
    public Task GroupEndAsync(CancellationToken cancellationToken = default) => _page.Context.Tracing.GroupEndAsync(cancellationToken);

    /// <summary>Records the network of the context to a HAR file until <see cref="StopHarAsync"/>.</summary>
    public Task StartHarAsync(string path, HarRecordOptions? options = null, CancellationToken cancellationToken = default) =>
        _page.Context.Tracing.StartHarAsync(path, options, cancellationToken);

    /// <summary>Stops the HAR recording and writes the file.</summary>
    public Task StopHarAsync(CancellationToken cancellationToken = default) => _page.Context.Tracing.StopHarAsync(cancellationToken);

    public async Task StartAsync(TracingOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (IsRecording)
        {
            throw new WebwrightException("Tracing is already in progress.");
        }

        options ??= new TracingOptions();
        await _page.Session.SendAsync(
            "Tracing.start",
            new { categories = string.Join(",", options.Categories), transferMode = "ReturnAsStream" },
            cancellationToken).ConfigureAwait(false);
        IsRecording = true;
    }

    /// <summary>Stops recording and returns the trace as JSON bytes. Optionally also writes it to <paramref name="path"/>.</summary>
    public async Task<byte[]> StopAsync(string? path = null, CancellationToken cancellationToken = default)
    {
        if (!IsRecording)
        {
            throw new WebwrightException("Tracing has not been started.");
        }

        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _completion = completion;
        await _page.Session.SendAsync("Tracing.end", null, cancellationToken).ConfigureAwait(false);
        var handle = await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        IsRecording = false;
        _completion = null;

        var bytes = await ReadStreamAsync(handle, cancellationToken).ConfigureAwait(false);
        if (path is not null)
        {
            var target = _page.Context.Browser.Paths.ResolveTrace(path);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
            await File.WriteAllBytesAsync(target, bytes, cancellationToken).ConfigureAwait(false);
        }

        return bytes;
    }

    private void OnEvent(string method, JsonElement parameters)
    {
        if (method == "Tracing.tracingComplete")
        {
            _completion?.TrySetResult(parameters.GetProperty("stream").GetString() ?? string.Empty);
        }
    }

    private async Task<byte[]> ReadStreamAsync(string handle, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        while (true)
        {
            var chunk = await _page.Session.SendAsync("IO.read", new { handle, size = 256 * 1024 }, cancellationToken).ConfigureAwait(false);
            var data = chunk.GetProperty("data").GetString() ?? string.Empty;
            var base64 = chunk.TryGetProperty("base64Encoded", out var encoded) && encoded.GetBoolean();
            var bytes = base64 ? Convert.FromBase64String(data) : Encoding.UTF8.GetBytes(data);
            buffer.Write(bytes, 0, bytes.Length);
            if (chunk.GetProperty("eof").GetBoolean())
            {
                break;
            }
        }

        await _page.Session.SendAsync("IO.close", new { handle }, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }
}

/// <summary>Page performance counters from the browser's Performance domain.</summary>
public static class PerformanceMetrics
{
    /// <summary>Reads the metrics (Timestamp, JSHeapUsedSize, LayoutCount, TaskDuration, ...) as a name-to-value map.</summary>
    internal static async Task<IReadOnlyDictionary<string, double>> ReadAsync(Page page, CancellationToken cancellationToken)
    {
        await page.Session.SendAsync("Performance.enable", null, cancellationToken).ConfigureAwait(false);
        var response = await page.Session.SendAsync("Performance.getMetrics", null, cancellationToken).ConfigureAwait(false);
        var metrics = new Dictionary<string, double>();
        foreach (var metric in response.GetProperty("metrics").EnumerateArray())
        {
            metrics[metric.GetProperty("name").GetString() ?? string.Empty] = metric.GetProperty("value").GetDouble();
        }

        return metrics;
    }
}
