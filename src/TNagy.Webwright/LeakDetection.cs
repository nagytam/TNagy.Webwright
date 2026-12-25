using TNagy.Webwright.Internal;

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
        var snapshot = HeapSnapshot.Read(path);
        var detachedNames = new Dictionary<int, string>();
        var objects = new Dictionary<long, HeapObject>();
        long total = 0;
        foreach (var node in snapshot.Nodes)
        {
            total += node.Size;
            var type = snapshot.TypeNames[node.Type];
            if (type is not ("object" or "closure" or "native"))
            {
                continue;
            }

            var name = snapshot.Strings[node.Name];

            // 2 means a DOM node that is no longer attached to a document.
            if (node.Detachedness == 2 && !name.StartsWith("Detached ", StringComparison.Ordinal))
            {
                if (!detachedNames.TryGetValue(node.Name, out var detached))
                {
                    detachedNames[node.Name] = detached = "Detached " + name;
                }

                name = detached;
            }

            objects[node.Id] = new HeapObject(name, type, node.Size);
        }

        return (objects, total);
    }

    private readonly record struct HeapObject(string Name, string Type, long Size);
}
