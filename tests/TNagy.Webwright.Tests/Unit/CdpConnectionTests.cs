using System.Text.Json;
using TNagy.Webwright.Internal.Cdp;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Unit;

[TestClass]
public class CdpConnectionTests
{
    private FakeTransport _transport = null!;
    private CdpConnection _connection = null!;

    [TestInitialize]
    public void Setup()
    {
        _transport = new FakeTransport();
        _connection = new CdpConnection(_transport);
    }

    [TestCleanup]
    public async Task Teardown() => await _connection.DisposeAsync();

    private static int IdOf(string sent) => JsonDocument.Parse(sent).RootElement.GetProperty("id").GetInt32();

    [TestMethod]
    public async Task CodeAwaitingAnEvent_DoesNotResumeOnTheReceivingThread()
    {
        await using var connection = new CdpConnection(new FakeTransport());
        var raised = new TaskCompletionSource();
        connection.EventReceived += _ => raised.TrySetResult();
        var dispatching = false;
        var dispatchThread = 0;

        async Task<bool> ResumedInsideDispatchAsync()
        {
            await raised.Task.ConfigureAwait(false);
            return Volatile.Read(ref dispatching) && Environment.CurrentManagedThreadId == dispatchThread;
        }

        var waiting = ResumedInsideDispatchAsync();
        dispatchThread = Environment.CurrentManagedThreadId;
        Volatile.Write(ref dispatching, true);
        connection.Dispatch("""{"method":"Test.event"}"""u8);
        Volatile.Write(ref dispatching, false);

        Assert.IsFalse(await waiting);
    }

    [TestMethod]
    public async Task SendAsync_SerializesMethodParamsAndOmitsNullSessionId()
    {
        var pending = _connection.SendAsync("Browser.getVersion", new { foo = 1 }, null);
        var sent = JsonDocument.Parse(await _transport.NextSentAsync()).RootElement;

        Assert.AreEqual("Browser.getVersion", sent.GetProperty("method").GetString());
        Assert.AreEqual(1, sent.GetProperty("params").GetProperty("foo").GetInt32());
        Assert.IsFalse(sent.TryGetProperty("sessionId", out _), "null sessionId must not be sent");

        _transport.Push($"{{\"id\":{sent.GetProperty("id").GetInt32()},\"result\":{{}}}}");
        await pending;
    }

    [TestMethod]
    public async Task SendAsync_IncludesSessionIdWhenProvided()
    {
        var pending = _connection.SendAsync("Page.enable", null, "session-7");
        var sent = JsonDocument.Parse(await _transport.NextSentAsync()).RootElement;
        Assert.AreEqual("session-7", sent.GetProperty("sessionId").GetString());

        _transport.Push($"{{\"id\":{sent.GetProperty("id").GetInt32()},\"result\":{{}}}}");
        await pending;
    }

    [TestMethod]
    public async Task SendAsync_ReturnsResultMatchedById_WhenRepliesArriveOutOfOrder()
    {
        var first = _connection.SendAsync("A.one", null, null);
        var firstId = IdOf(await _transport.NextSentAsync());
        var second = _connection.SendAsync("B.two", null, null);
        var secondId = IdOf(await _transport.NextSentAsync());

        _transport.Push($"{{\"id\":{secondId},\"result\":{{\"which\":\"second\"}}}}");
        _transport.Push($"{{\"id\":{firstId},\"result\":{{\"which\":\"first\"}}}}");

        Assert.AreEqual("first", (await first).GetProperty("which").GetString());
        Assert.AreEqual("second", (await second).GetProperty("which").GetString());
    }

    [TestMethod]
    public async Task SendAsync_ThrowsCdpException_WhenBrowserReturnsError()
    {
        var pending = _connection.SendAsync("Page.navigate", new { url = "x" }, null);
        var id = IdOf(await _transport.NextSentAsync());
        _transport.Push($"{{\"id\":{id},\"error\":{{\"code\":-32000,\"message\":\"Cannot navigate\"}}}}");

        var ex = await Assert.ThrowsAsync<CdpException>(async () => await pending);
        Assert.AreEqual("Page.navigate", ex.Method);
        StringAssert.Contains(ex.Message, "Cannot navigate");
    }

    [TestMethod]
    public async Task SendAsync_ReturnsEmptyObject_WhenResultIsMissing()
    {
        var pending = _connection.SendAsync("Page.close", null, null);
        var id = IdOf(await _transport.NextSentAsync());
        _transport.Push($"{{\"id\":{id}}}");

        var result = await pending;
        Assert.AreEqual(JsonValueKind.Object, result.ValueKind);
    }

    [TestMethod]
    public async Task EventReceived_IsRaisedWithSessionIdAndParams()
    {
        var tcs = new TaskCompletionSource<CdpEvent>();
        _connection.EventReceived += e => tcs.TrySetResult(e);

        _transport.Push("{\"method\":\"Page.loadEventFired\",\"sessionId\":\"s1\",\"params\":{\"timestamp\":42}}");

        var evt = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual("Page.loadEventFired", evt.Method);
        Assert.AreEqual("s1", evt.SessionId);
        Assert.AreEqual(42, evt.Params.GetProperty("timestamp").GetInt32());
    }

    [TestMethod]
    public async Task EventReceived_HasNullSessionId_ForBrowserLevelEvents()
    {
        var tcs = new TaskCompletionSource<CdpEvent>();
        _connection.EventReceived += e => tcs.TrySetResult(e);

        _transport.Push("{\"method\":\"Target.targetCreated\",\"params\":{}}");

        var evt = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsNull(evt.SessionId);
    }

    [TestMethod]
    public async Task ThrowingEventHandler_DoesNotStopTheReceiveLoop()
    {
        var tcs = new TaskCompletionSource();
        _connection.EventReceived += _ => throw new InvalidOperationException("boom");
        _connection.EventReceived += e => { if (e.Method == "after") tcs.TrySetResult(); };

        _transport.Push("{\"method\":\"first\",\"params\":{}}");
        _transport.Push("{\"method\":\"after\",\"params\":{}}");

        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [TestMethod]
    public async Task PendingCommands_FailWithTargetClosed_WhenConnectionCloses()
    {
        var pending = _connection.SendAsync("Page.reload", null, null);
        await _transport.NextSentAsync();

        _transport.Close();

        await Assert.ThrowsAsync<TargetClosedException>(async () => await pending);
        Assert.IsFalse(_connection.IsOpen);
    }

    [TestMethod]
    public async Task Closed_IsRaisedOnce_WhenConnectionCloses()
    {
        var count = 0;
        _connection.Closed += () => Interlocked.Increment(ref count);

        _transport.Close();
        await Eventually.UntilAsync(() => Volatile.Read(ref count) > 0, "the connection to report it closed");
        await _connection.DisposeAsync();
        _connection = new CdpConnection(new FakeTransport());

        Assert.AreEqual(1, count);
    }

    [TestMethod]
    public async Task SendAsync_ThrowsTargetClosed_AfterConnectionIsClosed()
    {
        _transport.Close();
        await Eventually.UntilAsync(async () =>
        {
            try
            {
                await _connection.SendAsync("Browser.getVersion", null, null);
                return false;
            }
            catch (TargetClosedException)
            {
                return true;
            }
        }, "sends to fail with TargetClosed");

        await Assert.ThrowsAsync<TargetClosedException>(async () =>
            await _connection.SendAsync("Browser.getVersion", null, null));
    }

    [TestMethod]
    public async Task SendAsync_CanBeCancelled()
    {
        using var cts = new CancellationTokenSource();
        var pending = _connection.SendAsync("Slow.command", null, null, cts.Token);
        await _transport.NextSentAsync();

        cts.Cancel();

        await Assert.ThrowsAsync<TaskCanceledException>(async () => await pending);
    }

    [TestMethod]
    public async Task ManyConcurrentCommands_AllReceiveTheirOwnReplies()
    {
        const int count = 200;
        var tasks = new List<Task<JsonElement>>();
        for (var i = 0; i < count; i++)
        {
            tasks.Add(_connection.SendAsync("Echo.value", new { i }, null));
        }

        var ids = new List<int>();
        for (var i = 0; i < count; i++)
        {
            var sent = JsonDocument.Parse(await _transport.NextSentAsync()).RootElement;
            ids.Add(sent.GetProperty("id").GetInt32());
            var value = sent.GetProperty("params").GetProperty("i").GetInt32();
            _transport.Push($"{{\"id\":{sent.GetProperty("id").GetInt32()},\"result\":{{\"value\":{value}}}}}");
        }

        var results = await Task.WhenAll(tasks);
        Assert.AreEqual(count, ids.Distinct().Count(), "every command gets a unique id");
        Assert.AreEqual(count, results.Select(r => r.GetProperty("value").GetInt32()).Distinct().Count());
    }
}
