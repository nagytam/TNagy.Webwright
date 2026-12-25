using System.Diagnostics;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Unit;

[TestClass]
public class WaiterPacingTests
{
    private static Task<int> Poll(Func<CancellationToken, Task<Attempt<int>>> attempt, double timeout, CancellationToken cancellationToken = default) =>
        Waiter.PollAsync(attempt, timeout, "testing", cancellationToken);

    [TestMethod]
    [DataRow(double.MaxValue)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(0)]
    public async Task VeryLongOrNoTimeouts_AreAccepted(double timeout) =>
        Assert.AreEqual(1, await Poll(_ => Task.FromResult(Attempt<int>.Done(1)), timeout));

    [TestMethod]
    public async Task Timeout_CancelsAnAttemptThatNeverReturns()
    {
        var clock = Stopwatch.StartNew();

        await Assert.ThrowsAsync<WebwrightTimeoutException>(() => Poll(
            async ct =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return Attempt<int>.Done(1);
            },
            100));

        Assert.IsTrue(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
    }

    [TestMethod]
    public async Task ASlowAttemptThatSucceeds_IsNotCutOffAtTheTimeout()
    {
        var value = await Poll(
            async ct =>
            {
                await Task.Delay(100, ct);
                return Attempt<int>.Done(7);
            },
            50);

        Assert.AreEqual(7, value);
    }

    [TestMethod]
    public async Task PausesGrow_SoThatShortWaitsEndQuicklyAndLongOnesPollRarely()
    {
        var clock = Stopwatch.StartNew();
        var times = new List<double>();

        await Poll(
            _ =>
            {
                times.Add(clock.Elapsed.TotalMilliseconds);
                return Task.FromResult(clock.ElapsedMilliseconds > 600 ? Attempt<int>.Done(0) : Attempt<int>.Pending("no"));
            },
            5_000);

        Assert.IsTrue(times[2] - times[0] < 80, $"the first retries took {times[2] - times[0]:0} ms");
        Assert.IsTrue(times.Count < 20, $"{times.Count} attempts in 600 ms");
    }
}

[TestClass]
public class CdpSessionRoutingTests
{
    private static async Task<List<string>> ReceivedAsync(Action<CdpConnection, List<string>> arrange)
    {
        var transport = new FakeTransport();
        await using var connection = new CdpConnection(transport);
        var seen = new List<string>();
        arrange(connection, seen);
        var last = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.EventReceived += e =>
        {
            if (e.Method == "Test.end")
            {
                last.TrySetResult();
            }
        };

        transport.Push("""{"method":"Test.browser"}""");
        transport.Push("""{"method":"Test.first","sessionId":"one"}""");
        transport.Push("""{"method":"Test.second","sessionId":"two"}""");
        transport.Push("""{"method":"Test.end"}""");
        await last.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return seen;
    }

    private static void Listen(CdpSession session, List<string> seen) =>
        session.EventReceived += (method, _) => seen.Add($"{session.SessionId ?? "browser"}:{method}");

    [TestMethod]
    public async Task EachSessionSeesOnlyItsOwnEvents()
    {
        var seen = await ReceivedAsync((connection, log) =>
        {
            Listen(new CdpSession(connection, null), log);
            Listen(new CdpSession(connection, "one"), log);
        });

        CollectionAssert.AreEqual(new[] { "browser:Test.browser", "one:Test.first", "browser:Test.end" }, seen);
    }

    [TestMethod]
    public async Task DisposingOneSession_LeavesAnotherWithTheSameIdSubscribed()
    {
        var seen = await ReceivedAsync((connection, log) =>
        {
            var disposed = new CdpSession(connection, "one");
            Listen(disposed, log);
            var kept = new CdpSession(connection, "one");
            Listen(kept, log);
            disposed.Dispose();
        });

        CollectionAssert.AreEqual(new[] { "one:Test.first" }, seen);
    }

    [TestMethod]
    public async Task AThrowingSubscriber_DoesNotStarveTheOthers()
    {
        var seen = await ReceivedAsync((connection, log) =>
        {
            var session = new CdpSession(connection, "two");
            session.EventReceived += (_, _) => throw new InvalidOperationException("boom");
            Listen(session, log);
        });

        CollectionAssert.AreEqual(new[] { "two:Test.second" }, seen);
    }

    [TestMethod]
    public async Task MessagesKeepTheirContent_AfterTheNextOneArrives()
    {
        var transport = new FakeTransport();
        await using var connection = new CdpConnection(transport);
        var first = connection.SendAsync("A.one", null, null);
        var second = connection.SendAsync("B.two", null, null);

        transport.Push("""{"id":1,"result":{"text":"ünïcode 😀"}}""");
        transport.Push("""{"id":2,"result":{"text":"later"}}""");
        await second;

        Assert.AreEqual("ünïcode 😀", (await first).GetProperty("text").GetString());
    }
}

[TestClass]
public class BrowserDiscoveryTests
{
    [TestMethod]
    [DataRow("/usr/bin/microsoft-edge", true)]
    [DataRow("C:/x/msedge.exe", true)]
    [DataRow("/Applications/Microsoft Edge", true)]
    [DataRow("/usr/bin/google-chrome", false)]
    public void IsEdge_JudgesByFileName(string path, bool edge) => Assert.AreEqual(edge, ChromeExecutable.IsEdge(path));

    [TestMethod]
    public void Resolve_RejectsAnUnknownChannel() =>
        Assert.ThrowsExactly<WebwrightException>(() => ChromeExecutable.Resolve(null, "firefox"));
    [TestMethod]
    public void TryFind_PrefersChromeThenOtherBrowsers()
    {
        var empty = Path.Combine(Path.GetTempPath(), "webwright-none-" + Guid.NewGuid().ToString("N"));
        var chrome = ChromeExecutable.ChromeCandidatePaths().First();
        var all = ChromeExecutable.CandidatePaths().ToArray();

        Assert.AreEqual(chrome, ChromeExecutable.TryFind(_ => true, empty));
        Assert.IsNull(ChromeExecutable.TryFind(_ => false, empty));
        Assert.IsTrue(ChromeExecutable.IsEdge(ChromeExecutable.TryFind(p => ChromeExecutable.IsEdge(p) && all.Contains(p), empty)!));
    }

    [TestMethod]
    [DataRow("msedge")]
    [DataRow("msedge-beta")]
    [DataRow("msedge-dev")]
    public void EdgeChannels_HaveCandidatePaths(string channel) => Assert.IsNotEmpty(ChromeExecutable.EdgeCandidatePaths(channel));
}
