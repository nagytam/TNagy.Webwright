using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Workers, page lifetime, cookie selection and response decoding.</summary>
[TestClass]
public class LifetimeAndDetailTests : BrowserTestBase
{
    private async Task<Worker> StartWorkerAsync(string script)
    {
        Server.Route("/worker.js", script, "application/javascript");
        Server.Route("/worker-page", "<!doctype html><title>w</title>");
        await Page.GotoAsync(Server.Url("/worker-page"));
        var created = new TaskCompletionSource<Worker>(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Worker += (_, worker) => created.TrySetResult(worker);
        await Page.EvaluateAsync<int>("(window.w = new Worker('/worker.js'), 0)");
        return await created.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [TestMethod]
    public async Task Worker_WaitForFunction_CallsAFunction()
    {
        var worker = await StartWorkerAsync("self.ready = false; setTimeout(() => self.ready = true, 300);");

        await worker.WaitForFunctionAsync("() => self.ready", 5_000);

        Assert.IsTrue(await worker.EvaluateAsync<bool>("self.ready"));
    }

    [TestMethod]
    public async Task Worker_ConsoleMessages_ArriveInOrder()
    {
        var worker = await StartWorkerAsync("self.say = () => { for (let i = 0; i < 300; i++) console.log(String(i)); };");
        var seen = new ConcurrentQueue<string>();
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        worker.ConsoleMessageReceived += message =>
        {
            seen.Enqueue(message.Text);
            if (seen.Count == 300)
            {
                all.TrySetResult();
            }
        };

        await worker.WaitForFunctionAsync("typeof self.say === 'function'");
        await worker.EvaluateAsync<int>("(self.say(), 0)");
        await all.Task.WaitAsync(TimeSpan.FromSeconds(10));

        CollectionAssert.AreEqual(Enumerable.Range(0, 300).Select(i => i.ToString()).ToArray(), seen.ToArray());
    }

    [TestMethod]
    public async Task WaitForServiceWorker_DoesNotRaiseTheEventAgain()
    {
        Server.Route("/sw-once.js", "self.addEventListener('install', () => self.skipWaiting());", "application/javascript");
        Server.Route("/once/", "<!doctype html><title>once</title>");
        var raised = 0;
        Context.ServiceWorkerCreated += _ => Interlocked.Increment(ref raised);
        await Page.GotoAsync(Server.Url("/once/"));
        await Page.EvaluateAsync<bool>(
            "navigator.serviceWorker.register('/sw-once.js', { scope: '/once/' }).then(() => navigator.serviceWorker.ready).then(() => true)");

        var first = await Context.WaitForServiceWorkerAsync();
        var second = await Context.WaitForServiceWorkerAsync();

        Assert.AreSame(first, second);
        Assert.AreEqual(1, Volatile.Read(ref raised));
    }

    [TestMethod]
    public async Task BrowserNewPage_ClosingThePageClosesItsContext()
    {
        var page = await Browser.NewPageAsync();
        var context = page.Context;

        await page.CloseAsync();

        CollectionAssert.DoesNotContain(Browser.Contexts.ToList(), context);
    }

    [TestMethod]
    public async Task BrowserNewPage_KeepsTheContextWhileItHasOtherPages()
    {
        var page = await Browser.NewPageAsync();
        var context = page.Context;
        var other = await context.NewPageAsync();

        await page.CloseAsync();

        CollectionAssert.Contains(Browser.Contexts.ToList(), context);
        Assert.AreEqual(2, await other.EvaluateAsync<int>("1 + 1"));
        await context.CloseAsync();
    }

    [TestMethod]
    public async Task ContextPage_ClosingItLeavesTheContext()
    {
        await Page.CloseAsync();

        CollectionAssert.Contains(Browser.Contexts.ToList(), Context);
    }

    [TestMethod]
    public async Task BrowserNewPage_ThatFails_LeavesNoContext()
    {
        var before = Browser.Contexts.Count;
        using var cancel = new CancellationTokenSource();
        var creating = Browser.NewPageAsync(cancellationToken: cancel.Token);
        cancel.CancelAfter(TimeSpan.FromMilliseconds(5));
        try
        {
            await (await creating).CloseAsync();
        }
        catch (OperationCanceledException)
        {
        }

        Assert.AreEqual(before, Browser.Contexts.Count);
    }

    [TestMethod]
    [DataRow("example.com", "/app", "http://example.com/application", false)]
    [DataRow("example.com", "/app", "http://example.com/app", true)]
    [DataRow("example.com", "/app/", "http://example.com/app/x", true)]
    [DataRow("example.com", "/", "http://api.example.com/", false)]
    [DataRow(".example.com", "/", "http://api.example.com/", true)]
    public void CookieMatcher_FollowsPathAndHostBoundaries(string domain, string path, string url, bool expected)
    {
        var cookie = new Cookie { Name = "a", Value = "1", Domain = domain, Path = path };

        Assert.AreEqual(expected, CookieMatcher.Matches(cookie, new Uri(url)));
    }

    [TestMethod]
    public void CookieMatcher_LeavesOutExpired_AndTreatsLoopbackAsSecure()
    {
        var expired = new Cookie { Name = "a", Value = "1", Domain = "example.com", Path = "/", Expires = 1 };
        var secure = new Cookie { Name = "a", Value = "1", Domain = "localhost", Path = "/", Secure = true };

        Assert.IsFalse(CookieMatcher.Matches(expired, new Uri("http://example.com/")));
        Assert.IsTrue(CookieMatcher.Matches(secure, new Uri("http://localhost/")));
    }

    [TestMethod]
    public async Task ResponseBodies_WithAByteOrderMark_AreDecodedWithoutIt()
    {
        Server.Handle("/bom", context =>
        {
            byte[] body = [.. Encoding.UTF8.GetPreamble(), .. "{\"n\":1}"u8];
            context.Response.ContentType = "application/json";
            context.Response.OutputStream.Write(body);
        });

        var api = await Context.ApiRequest.GetAsync(Server.Url("/bom"));
        var page = await Page.GotoAsync(Server.Url("/bom"));

        Assert.AreEqual("{\"n\":1}", await api.TextAsync());
        Assert.AreEqual(1, (await api.JsonAsync<JsonElement>()).GetProperty("n").GetInt32());
        Assert.AreEqual("{\"n\":1}", await page!.TextAsync());
        Assert.AreEqual(1, (await page.JsonAsync<JsonElement>()).GetProperty("n").GetInt32());
    }

    [TestMethod]
    public async Task Dispose_ClosesEveryBrowser_EvenWhenOneFails()
    {
        var playwright = await Playwright.CreateAsync();
        var first = await playwright.Chromium.LaunchAsync();
        var second = await playwright.Chromium.LaunchAsync();
        var unwritable = Directory.CreateTempSubdirectory("webwright-test-");
        try
        {
            // A directory cannot be written as a file.
            await first.NewContextAsync(new BrowserNewContextOptions { RecordHarPath = unwritable.FullName });

            await Assert.ThrowsAsync<WebwrightException>(async () => await playwright.DisposeAsync());

            Assert.IsFalse(first.IsConnected);
            Assert.IsFalse(second.IsConnected);
        }
        finally
        {
            unwritable.Delete();
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RouteHandlerException_IsReported(bool pageRoute)
    {
        var reported = new TaskCompletionSource<RouteFailure>(TaskCreationOptions.RunContinuationsAsynchronously);
        Context.RouteHandlerFailed += failure => reported.TrySetResult(failure);
        Func<Route, Task> broken = _ => throw new InvalidOperationException("boom");
        await (pageRoute ? Page.RouteAsync("**/broken", broken) : Context.RouteAsync("**/broken", broken));

        await Assert.ThrowsAsync<WebwrightException>(() => Page.GotoAsync(Server.Url("/broken")));

        var failure = await reported.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual("boom", failure.Exception.Message);
        StringAssert.EndsWith(failure.Request.Url, "/broken");
    }

    [TestMethod]
    public async Task RouteHandlerException_AfterTheRequestIsResolved_IsStillReported()
    {
        var reported = new TaskCompletionSource<RouteFailure>(TaskCreationOptions.RunContinuationsAsynchronously);
        Context.RouteHandlerFailed += failure => reported.TrySetResult(failure);
        await Context.RouteAsync("**/late", async route =>
        {
            await route.FulfillAsync(new RouteFulfillOptions { Body = "served" });
            throw new InvalidOperationException("after");
        });

        var response = await Page.GotoAsync(Server.Url("/late"));

        Assert.AreEqual("served", await response!.TextAsync());
        Assert.AreEqual("after", (await reported.Task.WaitAsync(TimeSpan.FromSeconds(10))).Exception.Message);
    }

    // A command the browser gets while the tab is going away may never be answered.
    [TestMethod]
    public async Task CommandsOnAClosedPage_FailInsteadOfHanging()
    {
        for (var i = 0; i < 20; i++)
        {
            var page = await Context.NewPageAsync();
            await page.CloseAsync();

            await Assert.ThrowsAsync<TargetClosedException>(
                () => page.EvaluateAsync<int>("1").WaitAsync(TimeSpan.FromSeconds(5)));
        }
    }

    [TestMethod]
    public async Task ClosingAPage_EndsAnEvaluationThatIsStillRunning()
    {
        var running = Page.EvaluateAsync<int>("new Promise(() => {})");
        await Page.EvaluateAsync<int>("0");

        await Page.CloseAsync();

        await Assert.ThrowsAsync<WebwrightException>(() => running.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [TestMethod]
    public async Task AClickThatClosesThePage_Succeeds()
    {
        for (var i = 0; i < 20; i++)
        {
            var page = await Context.NewPageAsync();
            await page.SetContentAsync("<button onclick='window.close()'>Close</button>");
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            page.Close += (_, _) => closed.TrySetResult();

            await page.GetByRole("button").ClickAsync();

            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
