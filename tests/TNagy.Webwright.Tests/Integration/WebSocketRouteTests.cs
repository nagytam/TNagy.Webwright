using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Page.RouteWebSocketAsync: mocked sockets answer the page without a server.</summary>
[TestClass]
public class WebSocketRouteTests : BrowserTestBase
{
    private const string ConnectAndSend = """
new Promise((resolve, reject) => {
  const ws = new WebSocket(URL);
  ws.onopen = () => ws.send(MESSAGE);
  ws.onmessage = (event) => resolve(event.data);
  ws.onerror = () => reject('error');
  setTimeout(() => reject('timeout'), 5000);
})
""";

    [TestMethod]
    public async Task Route_AnswersMessagesTheRouteSends()
    {
        var seen = new ConcurrentQueue<string>();
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Page.RouteWebSocketAsync("ws://mock.test/chat", route =>
        {
            route.Send("welcome");
            route.OnMessage(frame =>
            {
                seen.Enqueue(frame.Text!);
                received.TrySetResult(frame.Text!);
            });
        });
        await SetHtmlAsync("<p>chat</p>");

        var reply = await Page.EvaluateAsync<string>(ConnectAndSend
            .Replace("URL", "'ws://mock.test/chat'", StringComparison.Ordinal)
            .Replace("MESSAGE", "'hello'", StringComparison.Ordinal));

        Assert.AreEqual("welcome", reply);
        // The page sends its message on a separate call, so it can reach the route after the reply has arrived.
        Assert.AreEqual("hello", await received.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.AreEqual(1, seen.Count(s => s == "hello"));
    }

    [TestMethod]
    public async Task Route_MatchesOnlyItsUrlPattern()
    {
        await Page.RouteWebSocketAsync(new Regex("^ws://mock\\.test/quotes"), route => route.Send("price 42"));
        await SetHtmlAsync("<p>quotes</p>");

        var matched = await Page.EvaluateAsync<string>(ConnectAndSend
            .Replace("URL", "'ws://mock.test/quotes/eur'", StringComparison.Ordinal)
            .Replace("MESSAGE", "'x'", StringComparison.Ordinal));
        Assert.AreEqual("price 42", matched);

        // Not matched: the page gets an ordinary WebSocket, which is refused by this closed port.
        var unmatched = await Page.EvaluateAsync<string>("""
new Promise((resolve) => {
  const ws = new WebSocket('ws://127.0.0.1:1/other');
  ws.onerror = () => resolve('error');
  ws.onopen = () => resolve('open');
  setTimeout(() => resolve('timeout'), 5000);
})
""");
        Assert.AreEqual("error", unmatched);
    }

    [TestMethod]
    public async Task Route_ReceivesBinaryAndClosesTheSocket()
    {
        byte[]? received = null;
        await Page.RouteWebSocketAsync("ws://mock.test/bin", route =>
        {
            route.OnMessage(frame => received = frame.Binary);
            route.SendBinary([9, 8, 7]);
        });
        await SetHtmlAsync("<p>bin</p>");

        var bytes = await Page.EvaluateAsync<int[]>("""
new Promise((resolve) => {
  const ws = new WebSocket('ws://mock.test/bin');
  ws.binaryType = 'arraybuffer';
  ws.onmessage = (event) => resolve(Array.from(new Uint8Array(event.data)));
  ws.onopen = () => ws.send(new Uint8Array([1, 2, 3]));
  setTimeout(() => resolve(null), 5000);
})
""");
        CollectionAssert.AreEqual(new[] { 9, 8, 7 }, bytes);
        for (var i = 0; i < 50 && received is null; i++)
        {
            await Task.Delay(20);
        }

        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, received);
    }

    [TestMethod]
    public async Task Route_ClosesFromTheServerSide()
    {
        await Page.RouteWebSocketAsync("ws://mock.test/closing", route => route.Close(4001, "done"));
        await SetHtmlAsync("<p>closing</p>");

        var close = await Page.EvaluateAsync<string>("""
new Promise((resolve) => {
  const ws = new WebSocket('ws://mock.test/closing');
  ws.onclose = (event) => resolve(event.code + ' ' + event.reason + ' ' + ws.readyState);
  setTimeout(() => resolve('timeout'), 5000);
})
""");
        Assert.AreEqual("4001 done 3", close);
    }

    [TestMethod]
    public async Task Route_SeesCloseFromThePage()
    {
        string? closedAt = null;
        await Page.RouteWebSocketAsync("ws://mock.test/leave", route => route.OnClose(() => closedAt = "closed"));
        await SetHtmlAsync("<p>leave</p>");

        await Page.EvaluateAsync<int>("(() => { const ws = new WebSocket('ws://mock.test/leave'); ws.onopen = () => ws.close(1000, 'bye'); return 0; })()");
        for (var i = 0; i < 50 && closedAt is null; i++)
        {
            await Task.Delay(20);
        }

        Assert.AreEqual("closed", closedAt);
    }
}
