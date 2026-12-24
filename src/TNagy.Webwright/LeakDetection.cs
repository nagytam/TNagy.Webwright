using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>How one class changed between two heap snapshots.</summary>
public sealed record HeapClassGrowth(string Name, string Type, int Added, int Removed, long AddedSize, long RemovedSize)
{
    public int CountDelta => Added - Removed;

    public long SizeDelta => AddedSize - RemovedSize;
}

/// <summary>The difference between two heap snapshots, fastest growing classes first.</summary>
public sealed record HeapComparison(IReadOnlyList<HeapClassGrowth> Classes, long TotalSizeDelta);

/// <summary>Settings for <see cref="HeapProfiler.DetectLeaksAsync"/>.</summary>
public sealed class LeakDetectionOptions
{
    /// <summary>How many times the action runs between the two snapshots.</summary>
    public int Iterations { get; init; } = 5;

    /// <summary>Runs of the action before the first snapshot, so caches and lazy initialization are not reported.</summary>
    public int Warmup { get; init; } = 1;
}

/// <summary>The result of <see cref="HeapProfiler.DetectLeaksAsync"/>.</summary>
public sealed record LeakReport(IReadOnlyList<HeapClassGrowth> Suspects, HeapComparison Comparison)
{
    public bool HasSuspects => Suspects.Count > 0;
}

public sealed partial class HeapProfiler
{
    /// <summary>
    /// Compares two snapshots taken from the same page with <see cref="TakeSnapshotAsync"/>. Objects are matched by the
    /// ids V8 keeps stable between snapshots. Only objects, closures and native (DOM) nodes are compared; detached DOM
    /// nodes appear with names starting with "Detached ".
    /// </summary>
    public static HeapComparison CompareSnapshots(string beforePath, string afterPath)
    {
        var before = ReadObjects(beforePath);
        var after = ReadObjects(afterPath);
        var totals = new Dictionary<(string Name, string Type), HeapClassGrowth>();

        void Count(HeapObject item, bool added)
        {
            var key = (item.Name, item.Type);
            var growth = totals.GetValueOrDefault(key) ?? new HeapClassGrowth(item.Name, item.Type, 0, 0, 0, 0);
            totals[key] = added
                ? growth with { Added = growth.Added + 1, AddedSize = growth.AddedSize + item.Size }
                : growth with { Removed = growth.Removed + 1, RemovedSize = growth.RemovedSize + item.Size };
        }

        foreach (var (id, item) in after.Objects)
        {
            if (!before.Objects.ContainsKey(id))
            {
                Count(item, added: true);
            }
        }

        foreach (var (id, item) in before.Objects)
        {
            if (!after.Objects.ContainsKey(id))
            {
                Count(item, added: false);
            }
        }

        var classes = totals.Values.OrderByDescending(c => c.SizeDelta).ThenByDescending(c => c.CountDelta).ToArray();
        return new HeapComparison(classes, after.TotalSize - before.TotalSize);
    }

    /// <summary>
    /// Runs <paramref name="action"/> repeatedly and reports the classes that gained at least one instance per run.
    /// The action should leave the page as it found it (open and close a dialog, navigate away and back inside a
    /// single-page app). Suspects are candidates to investigate, not proof of a leak.
    /// </summary>
    public async Task<LeakReport> DetectLeaksAsync(Func<Task> action, LeakDetectionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        options ??= new LeakDetectionOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Iterations, 2, nameof(options));

        var directory = Directory.CreateTempSubdirectory("webwright-leaks-").FullName;
        try
        {
            for (var i = 0; i < options.Warmup; i++)
            {
                await action().ConfigureAwait(false);
            }

            var before = Path.Combine(directory, "before.heapsnapshot");
            var after = Path.Combine(directory, "after.heapsnapshot");
            await CollectGarbageAsync(cancellationToken).ConfigureAwait(false);
            await TakeSnapshotAsync(before, cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < options.Iterations; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await action().ConfigureAwait(false);
            }

            await CollectGarbageAsync(cancellationToken).ConfigureAwait(false);
            await TakeSnapshotAsync(after, cancellationToken).ConfigureAwait(false);

            var comparison = CompareSnapshots(before, after);
            var suspects = comparison.Classes.Where(c => c.CountDelta >= options.Iterations).ToArray();
            return new LeakReport(suspects, comparison);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static (Dictionary<long, HeapObject> Objects, long TotalSize) ReadObjects(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        var meta = root.GetProperty("snapshot").GetProperty("meta");
        var fields = meta.GetProperty("node_fields").EnumerateArray().Select(f => f.GetString()).ToArray();
        var typeNames = meta.GetProperty("node_types")[0].EnumerateArray().Select(t => t.GetString() ?? string.Empty).ToArray();
        var strings = root.GetProperty("strings").EnumerateArray().Select(s => s.GetString() ?? string.Empty).ToArray();
        var values = root.GetProperty("nodes").EnumerateArray().ToArray();

        var typeIndex = Array.IndexOf(fields, "type");
        var nameIndex = Array.IndexOf(fields, "name");
        var idIndex = Array.IndexOf(fields, "id");
        var sizeIndex = Array.IndexOf(fields, "self_size");
        var detachedIndex = Array.IndexOf(fields, "detachedness");

        var objects = new Dictionary<long, HeapObject>();
        long total = 0;
        for (var offset = 0; offset + fields.Length <= values.Length; offset += fields.Length)
        {
            var size = values[offset + sizeIndex].GetInt64();
            total += size;
            var type = typeNames[values[offset + typeIndex].GetInt32()];
            if (type is "object" or "closure" or "native")
            {
                var name = strings[values[offset + nameIndex].GetInt32()];

                // 2 means a DOM node that is no longer attached to a document.
                if (detachedIndex >= 0 && values[offset + detachedIndex].GetInt32() == 2 && !name.StartsWith("Detached ", StringComparison.Ordinal))
                {
                    name = "Detached " + name;
                }

                objects[values[offset + idIndex].GetInt64()] = new HeapObject(name, type, size);
            }
        }

        return (objects, total);
    }

    private readonly record struct HeapObject(string Name, string Type, long Size);
}
