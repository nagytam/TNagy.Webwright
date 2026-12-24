using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>Live memory held by one class (constructor name) in a heap snapshot.</summary>
public sealed record HeapClassSummary(string Name, string Type, int Count, long SelfSize);

/// <summary>Totals of a heap snapshot, with the biggest classes first.</summary>
public sealed record HeapSnapshotSummary(int NodeCount, long TotalSelfSize, IReadOnlyList<HeapClassSummary> TopClasses);

/// <summary>A node of a sampling heap profile: the call site that allocated memory, and what it allocated under it.</summary>
public sealed record SamplingNode(string FunctionName, string Url, int LineNumber, long SelfSize, IReadOnlyList<SamplingNode> Children)
{
    /// <summary>This node's self size plus everything allocated beneath it.</summary>
    public long TotalSize => SelfSize + Children.Sum(c => c.TotalSize);
}

/// <summary>
/// Memory profiling through the CDP HeapProfiler domain:
/// forced garbage collection, heap snapshots written to disk and summarized, and sampling profiles of allocations.
/// </summary>
public sealed partial class HeapProfiler
{
    private readonly Page _page;
    private bool _enabled;

    internal HeapProfiler(Page page)
    {
        _page = page;
    }

    /// <summary>Runs a full garbage collection in the page.</summary>
    public async Task CollectGarbageAsync(CancellationToken cancellationToken = default)
    {
        await EnsureEnabledAsync(cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("HeapProfiler.collectGarbage", null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes a heap snapshot of the page and writes it to <paramref name="path"/> in Chrome's .heapsnapshot format
    /// (loadable in Chrome DevTools' Memory panel). Returns the path written.
    /// </summary>
    public async Task<string> TakeSnapshotAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        await EnsureEnabledAsync(cancellationToken).ConfigureAwait(false);

        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        using var writer = new StreamWriter(fullPath, append: false, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        // Snapshot data arrives as addHeapSnapshotChunk events before the request completes.
        void OnEvent(string method, JsonElement parameters)
        {
            if (method == "HeapProfiler.addHeapSnapshotChunk")
            {
                writer.Write(parameters.GetProperty("chunk").GetString());
            }
        }

        _page.Session.EventReceived += OnEvent;
        try
        {
            await _page.Session.SendAsync(
                "HeapProfiler.takeHeapSnapshot",
                new { reportProgress = false, captureNumericValue = false, treatGlobalObjectsAsRoots = true },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _page.Session.EventReceived -= OnEvent;
        }

        writer.Flush();
        return fullPath;
    }

    /// <summary>
    /// Reads a .heapsnapshot file written by <see cref="TakeSnapshotAsync"/> and totals it by class.
    /// The file is parsed in memory, so very large snapshots need correspondingly large memory.
    /// </summary>
    public static HeapSnapshotSummary SummarizeSnapshot(string path, int topClasses = 20)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(topClasses, 1);

        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        var meta = root.GetProperty("snapshot").GetProperty("meta");
        var fields = meta.GetProperty("node_fields").EnumerateArray().Select(f => f.GetString()).ToArray();
        var typeNames = meta.GetProperty("node_types")[0].EnumerateArray().Select(t => t.GetString() ?? string.Empty).ToArray();
        var strings = root.GetProperty("strings").EnumerateArray().Select(s => s.GetString() ?? string.Empty).ToArray();
        var nodes = root.GetProperty("nodes");

        var typeIndex = Array.IndexOf(fields, "type");
        var nameIndex = Array.IndexOf(fields, "name");
        var sizeIndex = Array.IndexOf(fields, "self_size");
        var stride = fields.Length;

        var values = nodes.EnumerateArray().ToArray();
        var nodeCount = values.Length / stride;
        var totals = new Dictionary<(string Name, string Type), (int Count, long Size)>();
        long totalSize = 0;

        for (var n = 0; n < nodeCount; n++)
        {
            var offset = n * stride;
            var type = typeNames[values[offset + typeIndex].GetInt32()];
            var name = strings[values[offset + nameIndex].GetInt32()];
            var size = values[offset + sizeIndex].GetInt64();
            totalSize += size;

            totals.TryGetValue((name, type), out var entry);
            totals[(name, type)] = (entry.Count + 1, entry.Size + size);
        }

        var top = totals
            .OrderByDescending(t => t.Value.Size)
            .Take(topClasses)
            .Select(t => new HeapClassSummary(t.Key.Name, t.Key.Type, t.Value.Count, t.Value.Size))
            .ToArray();

        return new HeapSnapshotSummary(nodeCount, totalSize, top);
    }

    /// <summary>Starts recording allocations, sampling roughly one allocation every <paramref name="samplingIntervalBytes"/> bytes.</summary>
    public async Task StartSamplingAsync(int samplingIntervalBytes = 32768, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(samplingIntervalBytes, 1);
        await EnsureEnabledAsync(cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync(
            "HeapProfiler.startSampling",
            new { samplingInterval = samplingIntervalBytes },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stops sampling and returns the allocation tree, rooted at the page's top-level frame.</summary>
    public async Task<SamplingNode> StopSamplingAsync(CancellationToken cancellationToken = default)
    {
        var result = await _page.Session.SendAsync("HeapProfiler.stopSampling", null, cancellationToken).ConfigureAwait(false);
        return ReadNode(result.GetProperty("profile").GetProperty("head"));
    }

    private async Task EnsureEnabledAsync(CancellationToken cancellationToken)
    {
        if (_enabled)
        {
            return;
        }

        await _page.Session.SendAsync("HeapProfiler.enable", null, cancellationToken).ConfigureAwait(false);
        _enabled = true;
    }

    private static SamplingNode ReadNode(JsonElement node)
    {
        var frame = node.GetProperty("callFrame");
        var name = frame.GetProperty("functionName").GetString();
        var children = node.TryGetProperty("children", out var kids)
            ? kids.EnumerateArray().Select(ReadNode).ToArray()
            : Array.Empty<SamplingNode>();
        return new SamplingNode(
            string.IsNullOrEmpty(name) ? "(anonymous)" : name,
            frame.GetProperty("url").GetString() ?? string.Empty,
            frame.TryGetProperty("lineNumber", out var line) ? line.GetInt32() : 0,
            node.TryGetProperty("selfSize", out var size) ? size.GetInt64() : 0,
            children);
    }
}
