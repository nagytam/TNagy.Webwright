using TNagy.Webwright.Internal;
using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class PopupWorkerEventTests : BrowserTestBase
{
    private const string Popup = """
        <title>popup</title>
        <script>document.title = 'popup ' + innerWidth + ' ' + navigator.userAgent + ' ' + !!window.opener;</script>
        <button onclick="this.textContent='pressed'">Press</button>
        """;

    private async Task OpenOpenerAsync(string html)
    {
        Server.Route("/popup", Popup);
        Server.Route("/opener", html);
        await Page.GotoAsync(Server.Url("/opener"));
    }

    [TestMethod]
    [DataRow("<button onclick=\"window.open('/popup')\">open</button>", true)]
    [DataRow("<button onclick=\"window.open('/popup', '_blank', 'width=300,height=200')\">open</button>", true)]
    [DataRow("<a target=_blank rel=opener href=\"/popup\">open</a>", true)]
    [DataRow("<a target=_blank href=\"/popup\">open</a>", false)]
    public async Task Popups_AreTracked_AndGetContextOptionsBeforeTheirScripts(string opener, bool hasOpenerInScript)
    {
        await using var context = await Browser.NewContextAsync(new() { ViewportSize = new(640, 480), UserAgent = "TNagy.Webwright-Test" });
        var page = await context.NewPageAsync();
        Server.Route("/popup", Popup);
        Server.Route("/opener", opener);
        await page.GotoAsync(Server.Url("/opener"));
        var fromContext = context.WaitForPageAsync();

        var popup = await page.RunAndWaitForPopupAsync(() => page.ClickAsync("text=open"));

        Assert.AreSame(popup, await fromContext);
        Assert.AreSame(page, popup.Opener);
        CollectionAssert.AreEqual(new[] { page, popup }, context.Pages.ToArray());
        // The load state can already be reached on about:blank before the popup navigates, so wait for the URL itself.
        await popup.WaitForUrlAsync(Server.Url("/popup"));
        await popup.WaitForLoadStateAsync();
        Assert.AreEqual(Server.Url("/popup"), popup.Url);
        Assert.AreEqual($"popup 640 TNagy.Webwright-Test {(hasOpenerInScript ? "true" : "false")}", await popup.TitleAsync());
        await popup.ClickAsync("button");
        await Expect(popup.Locator("button")).ToHaveTextAsync("pressed");
    }

    [TestMethod]
    [DataRow("window.open()")]
    [DataRow("window.open('about:blank')")]
    public async Task BlankPopups_CanBeScriptedByTheOpenerAndByUs(string open)
    {
        await OpenOpenerAsync($"<button onclick=\"const w = {open}; w.document.write('<input id=written>')\">open</button>");

        var popup = await Page.RunAndWaitForPopupAsync(() => Page.ClickAsync("button"), timeout: 10_000);
        await popup.WaitForLoadStateAsync(timeout: 10_000);

        await popup.FillAsync("#written", "yes", new() { Timeout = 10_000 });
        await Expect(popup.Locator("#written")).ToHaveValueAsync("yes");
        Assert.AreEqual(1280, await popup.EvaluateAsync<int>("innerWidth"));
    }

    [TestMethod]
    public async Task ClosedPopups_LeaveTheContext()
    {
        await OpenOpenerAsync("<button onclick=\"window.w = window.open('/popup')\">open</button>");
        var popup = await Page.RunAndWaitForPopupAsync(() => Page.ClickAsync("button"));
        var closed = new TaskCompletionSource();
        popup.Close += (_, _) => closed.TrySetResult();

        await Page.EvaluateAsync<object>("window.w.close()");

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsTrue(popup.IsClosed);
        Assert.AreEqual(1, Context.Pages.Count);
    }

    [TestMethod]
    public async Task PageError_ReportsUncaughtExceptionsFromThePageAndItsFrames()
    {
        var errors = new List<string>();
        Page.PageError += (_, e) => { lock (errors) { errors.Add(e); } };
        Server.Route("/failing", "<script>null.boom()</script>");
        Server.Route("/errors", $$"""
            <iframe src="{{Server.CrossSiteUrl("/failing")}}"></iframe>
            <script>
              setTimeout(() => { throw new RangeError('out: of range'); });
              setTimeout(() => { throw 'just text'; });
              Promise.reject(new Error('rejected'));
            </script>
            """);

        await Page.GotoAsync(Server.Url("/errors"));

        await Waiter.PollAsync(
            _ => Task.FromResult(errors.Count >= 4 ? Attempt<bool>.Done(true) : Attempt<bool>.Pending($"{errors.Count} errors")),
            10_000,
            "waiting for errors");
        string[] seen;
        lock (errors)
        {
            seen = errors.ToArray();
        }

        // The argument is the stack, or "Name: message" for an error without one.
        var range = seen.Single(e => e.StartsWith("RangeError: out: of range", StringComparison.Ordinal));
        StringAssert.Contains(range, "/errors");
        Assert.IsTrue(seen.Contains("just text"));
        Assert.IsTrue(seen.Any(e => e.StartsWith("Error: rejected", StringComparison.Ordinal)));
        Assert.IsTrue(seen.Any(e => e.StartsWith("TypeError", StringComparison.Ordinal) && e.Contains("boom", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task Crash_IsReported_AndFailsPendingAndLaterCalls()
    {
        // On the Ubuntu CI runner, Chrome loses the renderer without sending a crash event (the page stops answering
        // and Inspector.targetCrashed never arrives). The crash path is still covered on macOS and Windows.
        if (OperatingSystem.IsLinux())
        {
            Assert.Inconclusive("Chrome on the Linux CI runner does not report a renderer crash.");
        }

        var crashed = new TaskCompletionSource<Page>();
        Page.Crash += (_, p) => crashed.TrySetResult(p);
        var events = new List<string>();
        Page.Session.EventReceived += (method, _) =>
        {
            lock (events)
            {
                events.Add(method);
            }
        };
        var pending = Page.EvaluateAsync<int>("new Promise(() => {})");

        var crash = Page.Session.SendAsync("Page.crash");

        if (await Task.WhenAny(crashed.Task, Task.Delay(TimeSpan.FromSeconds(10))) != crashed.Task)
        {
            string[] seen;
            lock (events)
            {
                seen = events.Distinct().ToArray();
            }

            // A renderer that has crashed cannot answer, so this tells whether the page is still alive.
            var probe = await Page.Session.SendAsync("Runtime.evaluate", new { expression = "1" })
                .WaitAsync(TimeSpan.FromSeconds(3))
                .ContinueWith(t => t.IsCompletedSuccessfully ? "answered" : "no answer", TaskScheduler.Default);

            Assert.Fail($"No crash event. Page.crash: {crash.Status} {crash.Exception?.InnerException?.Message}; "
                + $"pending evaluation: {pending.Status} {pending.Exception?.InnerException?.Message}; browser {Browser.Version}; "
                + $"page closed: {Page.IsClosed}; events seen: {string.Join(", ", seen)}; "
                + $"renderer probe: {probe}.");
        }

        Assert.AreSame(Page, await crashed.Task);
        Assert.IsTrue(Page.IsCrashed);
        var error = await Assert.ThrowsExactlyAsync<TargetClosedException>(() => pending.WaitAsync(TimeSpan.FromSeconds(10)));
        StringAssert.Contains(error.Message, "crashed");
        await Assert.ThrowsExactlyAsync<TargetClosedException>(() => Page.EvaluateAsync<int>("1"));
        await Page.CloseAsync();
        Assert.AreEqual(0, Context.Pages.Count);
    }

    [TestMethod]
    public async Task Workers_CanBeEvaluated_AndReportEventsAndTermination()
    {
        Server.Route("/worker.js", """
            self.answer = 42;
            console.log('from worker');
            setTimeout(() => { throw new Error('worker failed'); });
            """, "text/javascript");
        Server.Route("/workers", "<p>host</p>");
        await Page.GotoAsync(Server.Url("/workers"));
        var log = new TaskCompletionSource<string>();
        var pageLog = new TaskCompletionSource<string>();
        var failure = new TaskCompletionSource<PageError>();
        Page.Console += (_, m) => pageLog.TrySetResult(m.Text);
        Page.Worker += (_, w) =>
        {
            w.ConsoleMessageReceived += m => log.TrySetResult(m.Text);
            w.Error += e => failure.TrySetResult(e);
        };

        var worker = await Page.RunAndWaitForWorkerAsync(() => Page.EvaluateAsync<object>("void (window.w = new Worker('/worker.js'))"));

        Assert.AreEqual(Server.Url("/worker.js"), worker.Url);
        Assert.AreEqual("from worker", await log.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.AreEqual("from worker", await pageLog.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.AreEqual("worker failed", (await failure.Task.WaitAsync(TimeSpan.FromSeconds(10))).Message);
        await worker.WaitForFunctionAsync("self.answer");
        Assert.AreEqual(43, await worker.EvaluateAsync<int>("answer + 1"));
        Assert.AreSame(worker, Page.Workers.Single());

        var closed = new TaskCompletionSource();
        worker.Closed += _ => closed.TrySetResult();
        await Page.EvaluateAsync<object>("window.w.terminate()");
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual(0, Page.Workers.Count);
        await Assert.ThrowsExactlyAsync<TargetClosedException>(() => worker.EvaluateAsync<int>("1"));
    }

    [TestMethod]
    public async Task ServiceWorkers_CanBeEvaluated()
    {
        Server.Route("/sw.js", "self.answer = 7; self.addEventListener('activate', () => console.log('active'));", "text/javascript");
        Server.Route("/sw-host", "<p>host</p>");
        await Page.GotoAsync(Server.Url("/sw-host"));
        var created = Context.WaitForServiceWorkerAsync();

        await Page.EvaluateAsync<object>("navigator.serviceWorker.register('/sw.js').then(() => null)");

        var worker = await created;
        Assert.AreEqual(Server.Url("/sw.js"), worker.Url);
        await worker.WaitForFunctionAsync("self.answer");
        Assert.AreEqual(7, await worker.EvaluateAsync<int>("answer"));
        Assert.AreSame(worker, Context.ServiceWorkers.Single());
        Assert.AreSame(worker, await Context.WaitForServiceWorkerAsync());
    }
}
