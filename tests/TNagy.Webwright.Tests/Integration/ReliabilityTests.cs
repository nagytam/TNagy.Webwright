using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Timeouts, resource use and ordering: behaviour that only shows when something goes wrong or runs long.</summary>
[TestClass]
public class ReliabilityTests : BrowserTestBase
{
    [TestMethod]
    public async Task Locators_DoNotKeepRemovedElementsAlive()
    {
        await SetHtmlAsync("<div id=list></div><input id=box>");
        await Page.EvaluateAsync<int>("(() => { const el = document.createElement('p'); el.textContent = 'row'; list.appendChild(el); window.weak = new WeakRef(el); return 0; })()");

        var row = Page.Locator("#list p");
        Assert.AreEqual(1, await row.CountAsync());
        Assert.IsTrue(await row.IsVisibleAsync());
        Assert.AreEqual("row", await row.TextContentAsync());
        await row.ClickAsync();
        await row.WaitForAsync();
        await Assertions.Expect(row).ToHaveTextAsync("row");
        await row.ScreenshotAsync();

        await Page.EvaluateAsync<int>("(list.replaceChildren(), 0)");
        // Releases are sent without waiting; a round trip puts them behind us.
        await Page.EvaluateAsync<int>("0");
        await Page.HeapProfiler.CollectGarbageAsync();

        Assert.IsTrue(await Page.EvaluateAsync<bool>("weak.deref() === undefined"), "the removed element is still referenced");
    }

    [TestMethod]
    public async Task ElementHandles_HandedToTheCaller_StayUsable()
    {
        await SetHtmlAsync("<button>Keep</button>");

        await using var handle = await Page.GetByRole("button").ElementHandleAsync();
        await Page.Locator("button").CountAsync();

        Assert.AreEqual("Keep", await handle.TextContentAsync());
        await handle.ClickAsync();
        Assert.AreEqual("Keep", await handle.TextContentAsync());
    }

    [TestMethod]
    public async Task Timeout_AppliesWhileThePageCannotAnswer()
    {
        await SetHtmlAsync("<button>Go</button>");
        var opened = new TaskCompletionSource<Dialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.DialogOpened += dialog => opened.TrySetResult(dialog);
        var blocked = Page.EvaluateAsync<int>("(alert('blocking'), 1)");
        var dialog = await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            var clock = Stopwatch.StartNew();
            await Assert.ThrowsAsync<WebwrightTimeoutException>(
                () => Page.GetByRole("button").ClickAsync(new ClickOptions { Timeout = 500 }));
            await Assert.ThrowsAsync<AssertionException>(
                () => Assertions.Expect(Page.GetByRole("button")).ToBeVisibleAsync(500));
            await Assert.ThrowsAsync<WebwrightTimeoutException>(
                () => Page.WaitForFunctionAsync("true", new WaitForFunctionOptions { Timeout = 500 }));
            Assert.IsTrue(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");
        }
        finally
        {
            await dialog.AcceptAsync();
        }

        Assert.AreEqual(1, await blocked);
    }

    [TestMethod]
    public async Task Cancellation_StopsAWaitingActionAndAssertion()
    {
        await SetHtmlAsync("<p>nothing</p>");
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => Page.ClickAsync("#missing", cancellationToken: cancel.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => Assertions.Expect(Page.Locator("#missing")).ToBeVisibleAsync(cancellationToken: cancel.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => Assertions.Expect(Page).ToHaveTitleAsync("never", cancellationToken: cancel.Token));
    }

    [TestMethod]
    public async Task Typing_MayTakeLongerThanTheActionTimeout()
    {
        await SetHtmlAsync("<input>");

        await Page.Locator("input").PressSequentiallyAsync("slowly", new TypeOptions { Delay = 200, Timeout = 500 });

        await Assertions.Expect(Page.Locator("input")).ToHaveValueAsync("slowly");
    }

    [TestMethod]
    public async Task ConsoleMessages_ArriveInTheOrderThePageLoggedThem()
    {
        const int count = 500;
        var received = new ConcurrentQueue<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.ConsoleMessageReceived += message =>
        {
            received.Enqueue(message.Text);
            if (received.Count == count)
            {
                done.TrySetResult();
            }
        };

        await Page.EvaluateAsync<int>($"(() => {{ for (let i = 0; i < {count}; i++) console.log(i); return 0; }})()");
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));

        CollectionAssert.AreEqual(Enumerable.Range(0, count).Select(i => i.ToString()).ToArray(), received.ToArray());
    }

    [TestMethod]
    public async Task ManyPages_EachReceiveOnlyTheirOwnEvents()
    {
        var pages = new List<Page>();
        var logs = new List<ConcurrentQueue<string>>();
        for (var i = 0; i < 5; i++)
        {
            var page = await Context.NewPageAsync();
            var log = new ConcurrentQueue<string>();
            page.ConsoleMessageReceived += m => log.Enqueue(m.Text);
            pages.Add(page);
            logs.Add(log);
        }

        await Task.WhenAll(pages.Select((p, i) => p.EvaluateAsync<int>($"(console.log('page {i}'), {i})")));

        for (var i = 0; i < pages.Count; i++)
        {
            var log = logs[i];
            var deadline = Stopwatch.StartNew();
            while (log.IsEmpty && deadline.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(10);
            }

            CollectionAssert.AreEqual(new[] { $"page {i}" }, log.ToArray());
        }
    }
}

[TestClass]
public class InputAndWaitingTests : BrowserTestBase
{
    [TestMethod]
    public async Task Typing_KeepsCharactersOutsideTheBasicPlaneWhole()
    {
        await SetHtmlAsync("<input>");

        await Page.Locator("input").TypeAsync("a😀b𝄞");

        Assert.AreEqual("a😀b𝄞", await Page.Locator("input").InputValueAsync());
    }

    [TestMethod]
    public async Task Click_SendsTheEventsInOrder()
    {
        await SetHtmlAsync("""
<button>b</button>
<script>
window.log = [];
for (const type of ['mousemove', 'mousedown', 'mouseup', 'click', 'dblclick'])
  document.querySelector('button').addEventListener(type, () => log.push(type));
</script>
""");

        await Page.Locator("button").DblClickAsync();

        Assert.AreEqual(
            "mousemove,mousedown,mouseup,click,mousedown,mouseup,click,dblclick",
            await Page.EvaluateAsync<string>("log.join()"));
    }

    [TestMethod]
    public async Task Tap_SendsTouchEventsThenAClick()
    {
        await SetHtmlAsync("""
<button>b</button>
<script>
window.log = [];
for (const type of ['touchstart', 'touchend', 'click']) document.querySelector('button').addEventListener(type, () => log.push(type));
</script>
""");
        await Page.Touchscreen.EnableAsync();

        await Page.Locator("button").TapAsync();

        await Page.WaitForFunctionAsync("() => log.length === 3");
        Assert.AreEqual("touchstart,touchend,click", await Page.EvaluateAsync<string>("log.join()"));
    }

    [TestMethod]
    public async Task TouchScroll_MovesByAboutTheRequestedDistance_InBothDirections()
    {
        await SetHtmlAsync("<div style='height:4000px;width:100px'></div>");
        await Page.Touchscreen.EnableAsync();

        await Page.Touchscreen.ScrollAsync(200, 500, 0, 300);
        await Page.WaitForFunctionAsync("() => scrollY > 250 && scrollY <= 300");

        await Page.Touchscreen.ScrollAsync(200, 200, 0, -150);
        await Page.WaitForFunctionAsync("() => scrollY > 100 && scrollY < 200");
    }

    [TestMethod]
    [DataRow("window.ready")]
    [DataRow("window.ready;")]
    [DataRow("() => window.ready")]
    [DataRow("function () { return window.ready; }")]
    [DataRow("async () => window.ready")]
    public async Task WaitForFunction_EvaluatesExpressionsAndFunctions(string expression)
    {
        await SetHtmlAsync("<p></p>");
        await Assert.ThrowsAsync<WebwrightTimeoutException>(
            () => Page.WaitForFunctionAsync(expression, new WaitForFunctionOptions { Timeout = 100 }));

        await Page.EvaluateAsync<int>("(setTimeout(() => window.ready = true, 50), 0)");

        await Page.WaitForFunctionAsync(expression);
        await Page.MainFrame.WaitForFunctionAsync(expression);
    }

    [TestMethod]
    public async Task ShortWaits_EndSoonAfterTheElementAppears()
    {
        await SetHtmlAsync("<div></div>");
        var fastest = TimeSpan.MaxValue;

        // The best of several, so that a busy machine does not fail the test.
        for (var i = 0; i < 5; i++)
        {
            await Page.EvaluateAsync<int>("(setTimeout(() => document.querySelector('div').innerHTML = '<b>x</b>', 5), 0)");
            var clock = Stopwatch.StartNew();
            await Page.Locator("b").TextContentAsync();
            fastest = clock.Elapsed < fastest ? clock.Elapsed : fastest;
            await Page.EvaluateAsync<int>("(document.querySelector('div').innerHTML = '', 0)");
        }

        Assert.IsTrue(fastest < TimeSpan.FromMilliseconds(90), $"fastest wait took {fastest.TotalMilliseconds:0} ms");
    }

    [TestMethod]
    public async Task WaitForUrl_AcceptsARegularExpression()
    {
        Server.Route("/start", "<title>s</title>");
        await Page.GotoAsync(Server.Url("/start"));
        await Page.EvaluateAsync<int>("(setTimeout(() => history.pushState({}, '', '/items/42'), 50), 0)");

        await Page.WaitForUrlAsync(new Regex(@"/items/\d+$"));

        StringAssert.EndsWith(Page.Url, "/items/42");
    }
}

[TestClass]
public class AssertionAndShortcutTests : BrowserTestBase
{
    [TestInitialize]
    public Task Load() => SetHtmlAsync("""
<a href="/docs/intro" data-kind="guide">Docs</a>
<select id=one><option value=a>Apple</option><option value=b>Banana</option></select>
<select id=many multiple><option value=a selected>A</option><option value=b>B</option><option value=c selected>C</option></select>
<input id=name onkeydown="if (event.key === 'Enter') this.dataset.entered = 'yes'">
""");

    [TestMethod]
    public async Task ToHaveAttribute_AcceptsARegularExpression()
    {
        var link = Page.GetByRole("link");

        await Assertions.Expect(link).ToHaveAttributeAsync("href", new Regex("^/docs/"));
        await Assertions.Expect(link).Not.ToHaveAttributeAsync("href", new Regex("^https:"));
        var failure = await Assert.ThrowsAsync<AssertionException>(
            () => Assertions.Expect(link).ToHaveAttributeAsync("missing", new Regex("."), 100));
        StringAssert.Contains(failure.Message, "attribute missing");
    }

    [TestMethod]
    public async Task ToHaveValues_ComparesTheSelectedOptionsInOrder()
    {
        var many = Page.Locator("#many");

        await Assertions.Expect(many).ToHaveValuesAsync(["a", "c"]);
        await Assertions.Expect(many).Not.ToHaveValuesAsync(["c", "a"]);

        await many.SelectOptionAsync("b");
        await Assertions.Expect(many).ToHaveValuesAsync(["b"]);
        await Assert.ThrowsAsync<EvaluationException>(() => Assertions.Expect(Page.Locator("#one")).ToHaveValuesAsync(["a"]));
    }

    [TestMethod]
    public async Task SelectOption_AcceptsASingleLabel()
    {
        var selected = await Page.Locator("#one").SelectOptionAsync("Banana");

        CollectionAssert.AreEqual(new[] { "b" }, selected.ToArray());
    }

    [TestMethod]
    public async Task PageShortcuts_ActOnTheMatchingElement()
    {
        await Page.FillAsync("#name", "Ada");
        await Page.PressAsync("#name", "Enter");
        await Page.DispatchEventAsync("a", "custom", new { detail = 1 });

        Assert.AreEqual("yes", await Page.Locator("#name").GetAttributeAsync("data-entered"));
        Assert.AreEqual("Docs", await Page.TextContentAsync("a"));
        Assert.AreEqual("Docs", await Page.InnerTextAsync("a"));
        Assert.IsTrue(await Page.IsVisibleAsync("a"));
        await Page.WaitForSelectorAsync("#one");
    }
}

[TestClass]
public class WebSocketAndNetworkWaitTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        Server.Route("/sockets", "<title>sockets</title>");
        Server.Route("/api/item", "item");
        await Page.GotoAsync(Server.Url("/sockets"));
    }

    [TestMethod]
    public async Task WebSocket_ReportsFramesBothWaysAndClosing()
    {
        var socket = await Page.RunAndWaitForWebSocketAsync(() => Page.EvaluateAsync<int>(
            $"(() => {{ window.ws = new WebSocket('{Server.WebSocketUrl("/echo")}'); ws.onopen = () => ws.send('hello'); return 0; }})()"));
        var sent = new ConcurrentQueue<string?>();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        socket.FrameSent += f => sent.Enqueue(f.Text);
        socket.Closed += _ => closed.TrySetResult();

        var echo = await socket.WaitForFrameAsync(f => !f.Sent);
        await Page.EvaluateAsync<int>("(ws.send(new Uint8Array([1, 2, 3])), 0)");
        var binary = await socket.WaitForFrameAsync(f => !f.Sent && f.Binary is not null);
        await Page.EvaluateAsync<int>("(ws.send('bye'), 0)");
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.AreEqual("hello", echo.Text);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, binary.Binary);
        Assert.IsTrue(socket.IsClosed);
        Assert.Contains("bye", sent);
        Assert.IsGreaterThanOrEqualTo(4, socket.Frames.Count);
    }

    [TestMethod]
    public async Task NetworkWaiters_MatchByGlobRegexAndPredicate()
    {
        Task Fetch() => Page.EvaluateAsync<string>("fetch('/api/item').then(r => r.text())");

        var request = await Page.RunAndWaitForRequestAsync(Fetch, "**/api/*");
        var response = await Page.RunAndWaitForResponseAsync(Fetch, r => r.Status == 200);

        var byRegex = Page.WaitForResponseAsync(new Regex("/api/item$"));
        var requestByRegex = Page.WaitForRequestAsync(new Regex("/api/item$"));
        await Fetch();

        StringAssert.EndsWith(request.Url, "/api/item");
        StringAssert.EndsWith(response.Url, "/api/item");
        Assert.AreEqual("GET", (await requestByRegex).Method);
        Assert.AreEqual(200, (await byRegex).Status);
    }

    [TestMethod]
    public async Task Unroute_StopsIntercepting()
    {
        Task<string?> Fetch() => Page.EvaluateAsync<string>("fetch('/api/item').then(r => r.text())");
        await Page.RouteAsync("**/api/*", route => route.FulfillAsync(new RouteFulfillOptions { Body = "faked" }));
        Assert.AreEqual("faked", await Fetch());

        await Page.UnrouteAsync("**/api/*");

        Assert.AreEqual("item", await Fetch());
    }
}
