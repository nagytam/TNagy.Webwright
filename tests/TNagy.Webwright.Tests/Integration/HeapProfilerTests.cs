using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class HeapProfilerTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        Server.Route("/heap", "<!doctype html><title>heap</title>");
        await Page.GotoAsync(Server.Url("/heap"));
    }

    [TestMethod]
    public async Task CollectGarbage_Completes()
    {
        await Page.HeapProfiler.CollectGarbageAsync();
    }

    [TestMethod]
    public async Task Snapshot_IsWrittenAndSummarized()
    {
        // 20,000 small objects that stay reachable from the global scope.
        await Page.EvaluateAsync<bool>("window.keep = Array.from({ length: 20000 }, (_, i) => ({ i, label: 'item' + i })); true");

        var path = Path.Combine(Path.GetTempPath(), $"webwright-{Guid.NewGuid():N}.heapsnapshot");
        try
        {
            var written = await Page.HeapProfiler.TakeSnapshotAsync(path);
            Assert.AreEqual(Path.GetFullPath(path), written);
            Assert.IsTrue(new FileInfo(written).Length > 0);

            var summary = HeapProfiler.SummarizeSnapshot(written);
            Assert.IsTrue(summary.NodeCount > 20000, $"expected over 20000 nodes, got {summary.NodeCount}");
            Assert.IsTrue(summary.TotalSelfSize > 0);

            var objects = summary.TopClasses.FirstOrDefault(c => c.Name == "Object" && c.Type == "object");
            Assert.IsNotNull(objects, "the retained plain objects should be reported by class");
            Assert.IsTrue(objects.Count >= 20000, $"expected at least 20000 Object instances, got {objects.Count}");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task Snapshot_SizesShrinkAfterTheObjectsAreReleased()
    {
        await Page.EvaluateAsync<bool>("window.keep = Array.from({ length: 20000 }, (_, i) => ({ i })); true");
        var before = Path.Combine(Path.GetTempPath(), $"webwright-{Guid.NewGuid():N}.heapsnapshot");
        var after = Path.Combine(Path.GetTempPath(), $"webwright-{Guid.NewGuid():N}.heapsnapshot");
        try
        {
            await Page.HeapProfiler.TakeSnapshotAsync(before);
            await Page.EvaluateAsync<bool>("window.keep = null; true");
            await Page.HeapProfiler.CollectGarbageAsync();
            await Page.HeapProfiler.TakeSnapshotAsync(after);

            var beforeSize = HeapProfiler.SummarizeSnapshot(before).TotalSelfSize;
            var afterSize = HeapProfiler.SummarizeSnapshot(after).TotalSelfSize;
            Assert.IsTrue(afterSize < beforeSize, $"expected heap to shrink: before={beforeSize} after={afterSize}");
        }
        finally
        {
            File.Delete(before);
            File.Delete(after);
        }
    }

    [TestMethod]
    public async Task Sampling_AttributesAllocationsToTheirCallSite()
    {
        await Page.HeapProfiler.StartSamplingAsync(samplingIntervalBytes: 1024);
        await Page.EvaluateAsync<bool>(
            "(function allocateHeavily() { window.junk = Array.from({ length: 50000 }, (_, i) => ({ i, s: 'v' + i })); return true; })()");
        var root = await Page.HeapProfiler.StopSamplingAsync();

        Assert.IsTrue(root.TotalSize > 0, "sampling should record allocations");
        Assert.IsTrue(ContainsFunction(root, "allocateHeavily"), "the allocating function should appear in the tree");
    }

    [TestMethod]
    public async Task Sampling_StopWithoutStart_Throws()
    {
        await Assert.ThrowsAsync<CdpException>(() => Page.HeapProfiler.StopSamplingAsync());
    }

    [TestMethod]
    public void SummarizeSnapshot_RejectsNonPositiveTopCount()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HeapProfiler.SummarizeSnapshot("unused.heapsnapshot", 0));
    }

    private static bool ContainsFunction(SamplingNode node, string name) =>
        node.FunctionName == name || node.Children.Any(c => ContainsFunction(c, name));
}
