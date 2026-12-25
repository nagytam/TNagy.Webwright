using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class NetworkEventTests : BrowserTestBase
{
    // Server paths are shared by the tests of the assembly, so each test uses its own prefix.
    private readonly string _prefix = "/n" + Guid.NewGuid().ToString("N")[..8];

    private string Path(string name) => _prefix + name;

    private string Url(string name) => Server.Url(Path(name));

    private void Route(string name, string body, string type = "text/html; charset=utf-8", int status = 200) =>
        Server.Route(Path(name), body, type, status: status);

    [TestMethod]
    public async Task Goto_ReturnsTheResponse_WithHeadersAndBody()
    {
        Route("/page", "<title>héllo</title>");

        var response = (await Page.GotoAsync(Url("/page")))!;

        Assert.AreEqual(200, response.Status);
        Assert.IsTrue(response.Ok);
        Assert.AreEqual(Url("/page"), response.Url);
        Assert.AreEqual("text/html; charset=utf-8", response.Headers["CONTENT-TYPE"]);
        Assert.AreEqual("<title>héllo</title>", await response.TextAsync());
        Assert.IsTrue(response.Request.IsNavigationRequest);
        Assert.AreEqual("document", response.Request.ResourceType);
        Assert.AreSame(Page.MainFrame, response.Frame);
        StringAssert.Contains((await response.Request.AllHeadersAsync())["user-agent"], "Chrome");
    }

    [TestMethod]
    public async Task Goto_ReturnsErrorResponses_AndNullWhenNothingIsRequested()
    {
        Route("/missing", "nope", status: 404);

        var missing = (await Page.GotoAsync(Url("/missing")))!;
        Assert.AreEqual(404, missing.Status);
        Assert.IsFalse(missing.Ok);
        Assert.AreEqual("nope", await missing.TextAsync());

        Assert.IsNull(await Page.GotoAsync(Url("/missing") + "#part"));
        Assert.IsNull(await Page.GotoAsync("about:blank"));
    }

    [TestMethod]
    public async Task Redirects_AreChained_AndGotoReturnsTheLastResponse()
    {
        Server.Redirect(Path("/a"), Path("/b"), 301);
        Server.Redirect(Path("/b"), Path("/c"));
        Route("/c", "done");
        var events = new ConcurrentQueue<string>();
        Page.Request += (_, r) => events.Enqueue($"request {r.Url[^2..]}");
        Page.Response += (_, r) => events.Enqueue($"response {r.Status} {r.Url[^2..]}");
        Page.RequestFinished += (_, r) => events.Enqueue($"finished {r.Url[^2..]}");

        var response = (await Page.GotoAsync(Url("/a")))!;

        Assert.AreEqual(200, response.Status);
        Assert.AreEqual(Url("/c"), response.Url);
        var second = response.Request.RedirectedFrom!;
        var first = second.RedirectedFrom!;
        Assert.AreEqual(Url("/a"), first.Url);
        Assert.IsNull(first.RedirectedFrom);
        Assert.AreSame(second, first.RedirectedTo);
        Assert.AreEqual(301, first.Response!.Status);
        Assert.AreEqual(Path("/b"), first.Response.Headers["location"]);
        await Assert.ThrowsExactlyAsync<WebwrightException>(() => first.Response.BodyAsync());
        CollectionAssert.AreEqual(
            new[] { "request /a", "response 301 /a", "finished /a", "request /b", "response 302 /b", "finished /b", "request /c", "response 200 /c" },
            events.Where(e => !e.Contains("ico")).Take(8).ToArray());
    }

    [TestMethod]
    public async Task ReloadAndHistory_ReturnResponses()
    {
        // Without the back-forward cache, history navigation requests the document again.
        await using var playwright = await Playwright.CreateAsync();
        var options = new BrowserTypeLaunchOptions();
        options.Args.Add("--disable-features=BackForwardCache");
        var browser = await playwright.Chromium.LaunchAsync(options);
        var page = await browser.NewPageAsync();
        Route("/one", "<p>1</p>");
        Route("/two", "<p>2</p>");
        await page.GotoAsync(Url("/one"));
        await page.GotoAsync(Url("/two"));

        Assert.AreEqual(Url("/two"), (await page.ReloadAsync())!.Url);
        var back = await page.GoBackAsync();
        Assert.IsTrue(back.Navigated);
        Assert.AreEqual(Url("/one"), back.Response?.Url);
        Assert.AreEqual(Url("/two"), (await page.GoForwardAsync()).Response?.Url);
        Assert.IsFalse((await page.GoForwardAsync()).Navigated);
    }

    [TestMethod]
    public async Task HistoryNavigationFromTheBackForwardCache_HasNoResponse()
    {
        Route("/cached-one", "<p>1</p>");
        Route("/cached-two", "<p>2</p>");
        await Page.GotoAsync(Url("/cached-one"));
        await Page.GotoAsync(Url("/cached-two"));
        var requests = new ConcurrentQueue<string>();
        Page.Request += (_, r) => requests.Enqueue(r.Url);

        var back = await Page.GoBackAsync();

        Assert.IsTrue(back.Navigated);
        Assert.AreEqual(Url("/cached-one"), Page.Url);
        Assert.AreEqual(back.Response is null, !requests.Contains(Url("/cached-one")));
    }

    [TestMethod]
    public async Task WaitForRequestAndResponse_SeePostDataAndBodies()
    {
        Route("/page", $"<button onclick=\"fetch('{Path("/api")}', {{method: 'POST', body: JSON.stringify({{n: 1}})}})\">go</button>");
        Route("/api", """{"answer": 42}""", "application/json");
        await Page.GotoAsync(Url("/page"));
        var request = Page.WaitForRequestAsync("**/api");

        var response = await Page.RunAndWaitForResponseAsync(() => Page.ClickAsync("button"), new Func<Response, bool>(r => r.Url.EndsWith("/api")));

        Assert.AreSame(await request, response.Request);
        Assert.AreEqual("POST", response.Request.Method);
        Assert.AreEqual("fetch", response.Request.ResourceType);
        Assert.AreEqual("""{"n":1}""", response.Request.PostData);
        Assert.AreEqual(42, (await response.JsonAsync<Dictionary<string, int>>())!["answer"]);
        Assert.IsNull(await response.FinishedAsync());
        await Assert.ThrowsExactlyAsync<WebwrightTimeoutException>(() => Page.WaitForRequestAsync("**/never", timeout: 200));
    }

    [TestMethod]
    public async Task FailedRequests_AreReported()
    {
        Route("/page", "<p></p>");
        await Page.GotoAsync(Url("/page"));
        var failed = new TaskCompletionSource<Request>();
        Context.RequestFailed += (_, r) => failed.TrySetResult(r);

        // Nothing listens on port 1.
        await Page.EvaluateAsync<bool>("fetch('http://localhost:1/x').then(() => true, () => false)");

        var request = await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        StringAssert.StartsWith(request.Failure, "net::ERR_");
        Assert.IsNull(await request.ResponseAsync());
    }

    [TestMethod]
    public async Task CrossSiteFramesWorkersAndPopups_ReportTheirRequests()
    {
        Route("/frame", $"<script>fetch('{Path("/from-frame")}'); new Worker('{Path("/frame-worker.js")}')</script>");
        Route("/from-frame", "frame");
        Route("/frame-worker.js", $"fetch('{Path("/from-frame-worker")}')", "text/javascript");
        Route("/from-frame-worker", "frame worker");
        Route("/worker.js", $"fetch('{Path("/from-worker")}')", "text/javascript");
        Route("/from-worker", "worker");
        Route("/popup", $"<script>fetch('{Path("/from-popup")}')</script>");
        Route("/from-popup", "popup");
        Route("/page", $"<iframe src='{Server.CrossSiteUrl(Path("/frame"))}'></iframe><script>new Worker('{Path("/worker.js")}'); window.open('{Path("/popup")}')</script>");
        var finished = new ConcurrentDictionary<string, Request>();
        Context.RequestFinished += (_, r) => finished[r.Url[r.Url.LastIndexOf('/')..]] = r;

        await Page.GotoAsync(Url("/page"));
        var expected = new[] { "/frame", "/from-frame", "/frame-worker.js", "/from-frame-worker", "/worker.js", "/from-worker", "/popup", "/from-popup" };
        await Page.WaitForFunctionAsync("true");
        await WaitUntilAsync(() => expected.All(finished.ContainsKey), () => "finished: " + string.Join(" ", finished.Keys));

        foreach (var (name, text) in new[] { ("/from-frame", "frame"), ("/from-worker", "worker"), ("/from-frame-worker", "frame worker") })
        {
            Assert.AreSame(Page, finished[name].Page, name);
            Assert.AreEqual(text, await finished[name].Response!.TextAsync(), name);
        }

        Assert.AreNotSame(Page, finished["/from-popup"].Page);
        Assert.AreSame(Page, finished["/from-popup"].Page!.Opener);
        Assert.AreEqual("popup", await finished["/from-popup"].Response!.TextAsync());
        var frame = finished["/frame"];
        Assert.IsTrue(frame.IsNavigationRequest);
        Assert.AreSame(Page.FrameByUrl(u => u.EndsWith("/frame")), frame.Frame);
        StringAssert.Contains(await frame.Response!.TextAsync(), "from-frame");
    }

    [TestMethod]
    public async Task WebSockets_ReportFramesAndClose()
    {
        Route("/page", "<p></p>");
        await Page.GotoAsync(Url("/page"));
        var received = new ConcurrentQueue<string?>();
        var closed = new TaskCompletionSource();
        Page.WebSocket += (_, socket) =>
        {
            socket.FrameReceived += (_, f) => received.Enqueue(f.Text);
            socket.Close += (_, _) => closed.TrySetResult();
        };

        var webSocket = await Page.RunAndWaitForWebSocketAsync(() => Page.EvaluateAsync<object>($$"""
            (() => {
              const s = new WebSocket('{{Server.WebSocketUrl(Path("/ws"))}}');
              s.binaryType = 'arraybuffer';
              s.onopen = () => { s.send('hello'); s.send(new Uint8Array([1, 0, 255])); };
              s.onmessage = e => { if (typeof e.data !== 'string') s.send('bye'); };
            })()
            """));

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual(Server.WebSocketUrl(Path("/ws")), webSocket.Url);
        Assert.IsTrue(webSocket.IsClosed);
        var binary = await webSocket.WaitForFrameAsync(f => !f.Sent && f.Binary is not null);
        CollectionAssert.AreEqual(new byte[] { 1, 0, 255 }, binary.Binary);
        CollectionAssert.AreEqual(
            new[] { "hello", null, "bye" },
            webSocket.Frames.Where(f => f.Sent).Select(f => f.Text).ToArray());
        CollectionAssert.AreEqual(new[] { "hello", null }, received.ToArray());
    }

    private static async Task WaitUntilAsync(Func<bool> condition, Func<string> state)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(50);
        }

        Assert.IsTrue(condition(), state());
    }
}

[TestClass]
public sealed class RoutingTests : BrowserTestBase
{
    private readonly string _prefix = "/r" + Guid.NewGuid().ToString("N")[..8];

    private string Path(string name) => _prefix + name;

    private string Url(string name) => Server.Url(Path(name));

    private void Route(string name, string body, string type = "text/html; charset=utf-8") => Server.Route(Path(name), body, type);

    private int Hits(string name) => Server.Requests.Count(r => r.Path == Path(name));

    private Task<string?> FetchAsync(string url, string init = "{}") =>
        Page.EvaluateAsync<string>($"fetch('{url}', {init}).then(r => r.text(), e => 'failed')");

    private async Task OpenAsync()
    {
        Route("/page", "<p></p>");
        await Page.GotoAsync(Url("/page"));
    }

    [TestMethod]
    public async Task Fulfill_AnswersWithoutTheServer()
    {
        await Page.RouteAsync("**/mocked", r => r.FulfillAsync(new()
        {
            Status = 201,
            Headers = new Dictionary<string, string> { ["x-mock"] = "yes", ["set-cookie"] = "a=1; Path=/\nb=2; Path=/" },
            Body = "<title>mocked</title>",
            ContentType = "text/html",
        }));

        var response = (await Page.GotoAsync(Url("/mocked")))!;

        Assert.AreEqual(201, response.Status);
        Assert.AreEqual("yes", response.Headers["x-mock"]);
        Assert.AreEqual("mocked", await Page.TitleAsync());
        Assert.AreEqual(0, Hits("/mocked"));
        CollectionAssert.AreEquivalent(new[] { "a", "b" }, (await Context.CookiesAsync()).Select(c => c.Name).ToArray());
    }

    [TestMethod]
    public async Task Fulfill_Json_AndFiles()
    {
        await OpenAsync();
        var file = System.IO.Path.GetTempFileName() + ".json";
        await File.WriteAllTextAsync(file, "[1,2]");
        try
        {
            await Page.RouteAsync("**/json", r => r.FulfillAsync(new() { Json = new { Name = "x" } }));
            await Page.RouteAsync("**/file", r => r.FulfillAsync(new() { Path = file }));

            Assert.AreEqual("""{"name":"x"}""", await FetchAsync(Url("/json")));
            Assert.AreEqual("[1,2]", await FetchAsync(Url("/file")));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [TestMethod]
    public async Task Continue_ChangesMethodHeadersBodyAndUrl()
    {
        await OpenAsync();
        Route("/target", "target");
        await Page.RouteAsync("**/source", r => r.ContinueAsync(new()
        {
            Url = Url("/target"),
            Method = "PUT",
            PostData = "changed",
            Headers = new Dictionary<string, string>(r.Request.Headers) { ["x-added"] = "1" },
        }));

        Assert.AreEqual("target", await FetchAsync(Url("/source"), "{method: 'POST', body: 'original'}"));

        var seen = Server.Requests.Single(r => r.Path == Path("/target"));
        Assert.AreEqual("PUT", seen.Method);
        Assert.AreEqual("changed", seen.Body);
        Assert.AreEqual("1", seen.Headers["x-added"]);
        Assert.AreEqual(0, Hits("/source"));
    }

    [TestMethod]
    public async Task Abort_FailsTheRequest()
    {
        await OpenAsync();
        await Page.RouteAsync(new Regex("/blocked$"), r => r.AbortAsync("blockedbyclient"));
        var failed = Page.WaitForRequestAsync("**/blocked");

        Assert.AreEqual("failed", await FetchAsync(Url("/blocked")));
        var request = await failed;
        await request.ResponseAsync();
        await Eventually.UntilAsync(() => request.Failure is not null, "the blocked request to fail");
        StringAssert.StartsWith(request.Failure, "net::ERR_BLOCKED_BY_CLIENT");
        await Assert.ThrowsExactlyAsync<NavigationException>(() => Page.GotoAsync(Url("/blocked")));
        Assert.AreEqual(0, Hits("/blocked"));
    }

    [TestMethod]
    public async Task AThrowingHandler_FailsTheRequest()
    {
        await OpenAsync();
        await Page.RouteAsync("**/boom", _ => throw new InvalidOperationException("boom"));

        Assert.AreEqual("failed", await FetchAsync(Url("/boom")));
    }

    [TestMethod]
    public async Task Routes_RunPageFirstNewestFirst_WithFallbackTimesAndUnroute()
    {
        await OpenAsync();
        Route("/x", "server");
        var order = new ConcurrentQueue<string>();
        Func<Route, Task> contextRoute = r =>
        {
            order.Enqueue("context");
            return r.FulfillAsync(new() { Body = "context" });
        };
        await Context.RouteAsync("**/x", contextRoute);
        await Page.RouteAsync("**/x", r =>
        {
            order.Enqueue("older");
            return r.FallbackAsync();
        });
        Func<string, bool> isX = url => url.EndsWith("/x");
        await Page.RouteAsync(isX, r =>
        {
            order.Enqueue("newest");
            return r.FallbackAsync();
        });
        await Page.RouteAsync("**/x", r => r.FulfillAsync(new() { Body = "once" }), new() { Times = 1 });

        Assert.AreEqual("once", await FetchAsync(Url("/x")));
        Assert.AreEqual("context", await FetchAsync(Url("/x")));
        CollectionAssert.AreEqual(new[] { "newest", "older", "context" }, order.ToArray());

        await Context.UnrouteAsync("**/x", contextRoute);
        Assert.AreEqual("server", await FetchAsync(Url("/x")));

        order.Clear();
        await Page.UnrouteAsync(isX);
        await Page.UnrouteAllAsync();
        Assert.AreEqual("server", await FetchAsync(Url("/x")));
        Assert.AreEqual(0, order.Count);
    }

    [TestMethod]
    public async Task Fetch_GetsTheRealResponseToModify()
    {
        await Context.AddCookiesAsync([new Cookie { Name = "session", Value = "s1", Url = Server.Url() }]);
        Route("/data", "real");
        await OpenAsync();
        await Page.RouteAsync("**/data", async route =>
        {
            var real = await route.FetchAsync();
            await route.FulfillAsync(new() { Response = real, Body = await real.TextAsync() + " and changed" });
        });

        Assert.AreEqual("real and changed", await FetchAsync(Url("/data")));
        StringAssert.Contains(Server.Requests.Single(r => r.Path == Path("/data")).CookieHeader, "session=s1");
    }

    [TestMethod]
    public async Task ContextRoutes_CoverPopupsFramesWorkersAndRedirectsFromRoutes()
    {
        Route("/page", $"<iframe src='{Server.CrossSiteUrl(Path("/frame"))}'></iframe><button onclick=\"window.open('{Path("/popup")}')\">open</button>");
        var hits = new ConcurrentQueue<string>();
        await Context.RouteAsync("**/mock-*", route =>
        {
            var name = route.Request.Url[(route.Request.Url.LastIndexOf('-') + 1)..];
            hits.Enqueue(name);
            return route.FulfillAsync(new()
            {
                ContentType = name == "worker.js" ? "text/javascript" : "text/plain",
                Headers = new Dictionary<string, string> { ["access-control-allow-origin"] = "*" },
                Body = name == "worker.js"
                    ? $"fetch('{Path("/mock-fromworker")}').then(r => r.text()).then(t => postMessage(t))"
                    : "mocked " + name,
            });
        });
        Route("/frame", $$"""
            <p id=frame></p><p id=worker></p>
            <script>
              fetch('{{Path("/mock-fromframe")}}').then(r => r.text()).then(t => document.getElementById('frame').textContent = t);
              new Worker('{{Path("/mock-worker.js")}}').onmessage = e => document.getElementById('worker').textContent = e.data;
            </script>
            """);
        Route("/popup", $"<p></p><script>fetch('{Path("/mock-frompopup")}').then(r => r.text()).then(t => document.querySelector('p').textContent = t)</script>");

        await Page.GotoAsync(Url("/page"));
        var frame = Page.FrameLocator("iframe");
        await Expect(frame.Locator("#frame")).ToHaveTextAsync("mocked fromframe");
        await Expect(frame.Locator("#worker")).ToHaveTextAsync("mocked fromworker");

        var popup = await Page.RunAndWaitForPopupAsync(() => Page.ClickAsync("button"));
        await Expect(popup.Locator("p")).ToHaveTextAsync("mocked frompopup");

        // A redirect made by a route is routed again.
        await Page.RouteAsync("**/start", r => r.FulfillAsync(new()
        {
            Status = 302,
            Headers = new Dictionary<string, string> { ["location"] = Path("/mock-redirected") },
        }));
        var response = (await Page.GotoAsync(Url("/start")))!;
        Assert.AreEqual("mocked redirected", await response.TextAsync());
        Assert.AreEqual(Url("/mock-redirected"), Page.Url);
    }

    [TestMethod]
    public async Task ContextRoutes_CoverTheDocumentsOfPopups_AndPageRoutesCoverCrossSiteFrames()
    {
        Route("/page", $"<iframe src='{Server.CrossSiteUrl(Path("/frame"))}'></iframe><button onclick=\"window.open('{Path("/popup")}')\">open</button>");
        await Context.RouteAsync("**/popup", r => r.FulfillAsync(new() { ContentType = "text/html", Body = "<title>mocked popup</title>" }));
        await Page.RouteAsync("**/frame", r => r.FulfillAsync(new() { ContentType = "text/html", Body = "<p>mocked frame</p>" }));

        await Page.GotoAsync(Url("/page"));
        await Expect(Page.FrameLocator("iframe").Locator("p")).ToHaveTextAsync("mocked frame");
        var popup = await Page.RunAndWaitForPopupAsync(() => Page.ClickAsync("button"));
        await popup.WaitForLoadStateAsync();

        Assert.AreEqual("mocked popup", await popup.TitleAsync());
        Assert.AreEqual(0, Hits("/popup") + Hits("/frame"));
    }

    [TestMethod]
    public async Task ContextRoutes_CoverServiceWorkers()
    {
        // A service worker's scope is the directory of its script, so this one stays clear of other tests.
        Route("/sw/page", "<p></p>");
        Route("/sw/sw.js", $$"""
            importScripts('{{Path("/sw/imported.js")}}');
            self.addEventListener('message', async e => {
              const text = await (await fetch('{{Path("/sw/api")}}')).text();
              e.source.postMessage(self.imported + ' ' + text);
            });
            """, "text/javascript");
        await Context.RouteAsync("**/sw/imported.js", r => r.FulfillAsync(new() { ContentType = "text/javascript", Body = "self.imported = 'mockedImport';" }));
        await Context.RouteAsync("**/sw/api", r => r.FulfillAsync(new() { Body = "mockedApi" }));
        var seen = Context.WaitForRequestAsync("**/sw/api");
        await Page.GotoAsync(Url("/sw/page"));

        var result = await Page.EvaluateAsync<string>($$"""
            (async () => {
              await navigator.serviceWorker.register('{{Path("/sw/sw.js")}}');
              const registration = await navigator.serviceWorker.ready;
              return await new Promise(resolve => {
                navigator.serviceWorker.onmessage = e => resolve(e.data);
                registration.active.postMessage('go');
              });
            })()
            """);

        Assert.AreEqual("mockedImport mockedApi", result);
        Assert.IsNotNull((await seen).ServiceWorker);
        Assert.IsNull((await seen).Page);
        Assert.AreEqual(0, Hits("/sw/api"));
    }

    [TestMethod]
    [DataRow("*.png", "http://a/x.png", false)]
    [DataRow("**/*.png", "http://a/b/x.png", true)]
    [DataRow("**/*.{png,jpg}", "http://a/x.jpg", true)]
    [DataRow("**/a?b=1", "http://h/a?b=1", true)]
    [DataRow("**/a?b=1", "http://h/axb=1", false)]
    [DataRow("http://h/*", "http://h/a/b", false)]
    [DataRow("http://h/**", "http://h/a/b", true)]
    public void Globs(string glob, string url, bool matches) =>
        Assert.AreEqual(matches, TNagy.Webwright.Internal.UrlMatcher.From(glob).Matches(url));
}

[TestClass]
public sealed class HarTests : BrowserTestBase
{
    [TestMethod]
    public async Task RecordedTraffic_CanBeReplayedWithoutTheServer()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".har");
        try
        {
            await using var server = TestServer.Start();
            server.Redirect("/start", "/page");
            server.Route("/page", "<title>recorded</title><p></p><script>fetch('/api?q=1', {method: 'POST', body: 'b'}).then(r => r.text()).then(t => document.querySelector('p').textContent = t)</script>", setCookie: "seen=1");
            server.Route("/api", "from server", "text/plain");

            await using (var recording = await Browser.NewContextAsync(new() { RecordHarPath = path }))
            {
                var page = await recording.NewPageAsync();
                await page.GotoAsync(server.Url("/start"));
                await Expect(page.Locator("p")).ToHaveTextAsync("from server");
                await page.WaitForLoadStateAsync(WaitUntilState.NetworkIdle);
            }

            // RecordHarPath writes the file when the context is disposed.

            using (var har = JsonDocument.Parse(await File.ReadAllTextAsync(path)))
            {
                var log = har.RootElement.GetProperty("log");
                Assert.AreEqual("1.2", log.GetProperty("version").GetString());
                var api = log.GetProperty("entries").EnumerateArray()
                    .Single(e => e.GetProperty("request").GetProperty("url").GetString()!.Contains("/api"));
                Assert.AreEqual("POST", api.GetProperty("request").GetProperty("method").GetString());
                Assert.AreEqual("b", api.GetProperty("request").GetProperty("postData").GetProperty("text").GetString());
                Assert.AreEqual("q", api.GetProperty("request").GetProperty("queryString")[0].GetProperty("name").GetString());
                Assert.AreEqual("from server", api.GetProperty("response").GetProperty("content").GetProperty("text").GetString());
            }

            var served = server.Requests.Count;
            await Context.RouteFromHarAsync(path);
            var response = (await Page.GotoAsync(server.Url("/start")))!;

            await Expect(Page.Locator("p")).ToHaveTextAsync("from server");
            Assert.AreEqual(server.Url("/page"), Page.Url);
            Assert.AreEqual("recorded", await Page.TitleAsync());
            Assert.AreEqual(302, response.Request.RedirectedFrom!.Response!.Status);
            Assert.AreEqual("failed", await Page.EvaluateAsync<string>("fetch('/unknown').then(() => 'ok', () => 'failed')"));
            Assert.AreEqual(served, server.Requests.Count);

            await Context.UnrouteAllAsync();
            await Context.RouteFromHarAsync(path, new() { NotFound = HarNotFound.Fallback });
            Assert.AreEqual("ok", await Page.EvaluateAsync<string>("fetch('/unknown').then(() => 'ok', () => 'failed')"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

[TestClass]
public sealed class ApiRequestTests : BrowserTestBase
{
    private readonly string _prefix = "/a" + Guid.NewGuid().ToString("N")[..8];

    private string Path(string name) => _prefix + name;

    private string Url(string name) => Server.Url(Path(name));

    [TestMethod]
    public async Task SharesCookiesWithTheContext_BothWays()
    {
        Server.Handle(Path("/login"), c =>
        {
            c.Response.AddHeader("Set-Cookie", "token=t1; Path=/; HttpOnly");
            c.Response.StatusCode = 302;
            c.Response.AddHeader("Location", Path("/me"));
        });
        Server.Route(Path("/me"), "me", "text/plain");
        await Context.AddCookiesAsync([new Cookie { Name = "from", Value = "browser", Url = Server.Url() }]);

        var response = await Context.ApiRequest.PostAsync(Url("/login"), new() { Form = new Dictionary<string, string> { ["user"] = "a b" } });

        Assert.AreEqual(200, response.Status);
        Assert.AreEqual(Url("/me"), response.Url);
        Assert.AreEqual("me", await response.TextAsync());
        var login = Server.Requests.Single(r => r.Path == Path("/login"));
        Assert.AreEqual("user=a+b", login.Body);
        Assert.AreEqual("from=browser", login.CookieHeader);
        var me = Server.Requests.Single(r => r.Path == Path("/me"));
        Assert.AreEqual("GET", me.Method);
        StringAssert.Contains(me.CookieHeader, "token=t1");
        var stored = (await Context.CookiesAsync()).Single(c => c.Name == "token");
        Assert.IsTrue(stored.HttpOnly);

        Server.Handle(Path("/logout"), c => c.Response.AddHeader("Set-Cookie", "token=; Path=/; Max-Age=0"));
        await Page.ApiRequest.GetAsync(Url("/logout"));
        Assert.IsFalse((await Context.CookiesAsync()).Any(c => c.Name == "token"));
    }

    [TestMethod]
    public async Task Standalone_HasItsOwnCookies_AndSendsJsonParamsAndHeaders()
    {
        Server.Handle(Path("/echo"), c =>
        {
            c.Response.AddHeader("Set-Cookie", "own=1; Path=/");
            c.Response.ContentType = "application/json";
            c.Response.OutputStream.Write("""{"ok":true}"""u8);
        });
        await using var playwright = await Playwright.CreateAsync();
        await using var api = await playwright.ApiRequest.NewContextAsync(new()
        {
            BaseUrl = Server.Url(),
            ExtraHttpHeaders = new Dictionary<string, string> { ["x-key"] = "k" },
        });

        var first = await api.FetchAsync(Path("/echo"), new() { Method = "PATCH", Json = new { Id = 5 }, Params = new Dictionary<string, string> { ["q"] = "a&b" } });
        await api.DeleteAsync(Path("/echo"));

        Assert.IsTrue((await first.JsonAsync<Dictionary<string, bool>>())!["ok"]);
        var seen = Server.Requests.Where(r => r.Path == Path("/echo")).ToArray();
        Assert.AreEqual("PATCH", seen[0].Method);
        Assert.AreEqual("""{"id":5}""", seen[0].Body);
        Assert.AreEqual("?q=a%26b", seen[0].Query);
        Assert.AreEqual("k", seen[0].Headers["x-key"]);
        Assert.AreEqual("application/json", seen[0].Headers["content-type"]);
        Assert.AreEqual(string.Empty, seen[0].CookieHeader);
        Assert.AreEqual("own=1", seen[1].CookieHeader);
        Assert.AreEqual(0, (await Context.CookiesAsync()).Count);
    }

    [TestMethod]
    public async Task RedirectLimit_StatusAndTimeout()
    {
        Server.Redirect(Path("/loop"), Path("/loop"));
        Server.Handle(Path("/slow"), _ => Thread.Sleep(2000));
        var api = Context.ApiRequest;

        Assert.AreEqual(302, (await api.GetAsync(Url("/loop"), new() { MaxRedirects = 0 })).Status);
        await Assert.ThrowsExactlyAsync<WebwrightException>(() => api.GetAsync(Url("/loop"), new() { MaxRedirects = 3 }));
        await Assert.ThrowsExactlyAsync<WebwrightException>(() => api.GetAsync(Url("/nothing"), new() { FailOnStatusCode = true }));
        await Assert.ThrowsExactlyAsync<WebwrightTimeoutException>(() => api.GetAsync(Url("/slow"), new() { Timeout = 300 }));
    }
}
