using System.Text;
using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class EmulationTests : BrowserTestBase
{
    /// <summary>What a page, frame or worker can see of the emulated environment.</summary>
    private const string Probe = """
        JSON.stringify({
          zone: Intl.DateTimeFormat().resolvedOptions().timeZone,
          locale: Intl.DateTimeFormat().resolvedOptions().locale,
          language: navigator.language,
          dark: self.matchMedia ? matchMedia('(prefers-color-scheme: dark)').matches : null,
          reduce: self.matchMedia ? matchMedia('(prefers-reduced-motion: reduce)').matches : null,
          print: self.matchMedia ? matchMedia('print').matches : null,
          ratio: self.devicePixelRatio ?? null,
          touch: navigator.maxTouchPoints ?? null,
          online: navigator.onLine,
          agent: navigator.userAgent
        })
        """;

    private sealed record Seen(string Zone, string Locale, string Language, bool? Dark, bool? Reduce, bool? Print, double? Ratio, int? Touch, bool Online, string Agent);

    private static async Task<Seen> ReadAsync(Func<string, Task<string?>> evaluate) =>
        System.Text.Json.JsonSerializer.Deserialize<Seen>((await evaluate(Probe))!, System.Text.Json.JsonSerializerOptions.Web)!;

    private static Task<Seen> ReadAsync(Page page) => ReadAsync(e => page.EvaluateAsync<string>(e));

    private static Task<Seen> ReadAsync(Frame frame) => ReadAsync(e => frame.EvaluateAsync<string>(e));

    private static Task<Seen> ReadAsync(Worker worker) => ReadAsync(e => worker.EvaluateAsync<string>(e));

    // The server is shared by all tests; requests are told apart by their query.
    private readonly string _run = Guid.NewGuid().ToString("N");

    private async Task<BrowserContext> NewContextAsync(BrowserNewContextOptions options)
    {
        var context = await Browser.NewContextAsync(options);
        context.SetDefaultTimeout(15_000);
        return context;
    }

    /// <summary>A page with a cross-site frame that runs a worker.</summary>
    private async Task<(Frame Frame, Worker Worker)> OpenFrameAndWorkerAsync(Page page)
    {
        Server.Route("/w.js", "onmessage = () => {};", "text/javascript");
        Server.Route("/inner", "<title>inner</title><script>new Worker('/w.js')</script>inner");
        Server.Route("/outer", $"<iframe name=child src='{Server.CrossSiteUrl("/inner")}'></iframe>");
        var worker = await page.RunAndWaitForWorkerAsync(() => page.GotoAsync(Server.Url("/outer?" + _run)));
        return (page.FrameByName("child")!, worker);
    }

    [TestMethod]
    public async Task ContextOptions_ReachThePageItsCrossSiteFramesPopupsAndWorkers()
    {
        await using var context = await NewContextAsync(new()
        {
            Locale = "de-DE",
            TimezoneId = "Asia/Tokyo",
            ColorScheme = ColorScheme.Dark,
            ReducedMotion = ReducedMotion.Reduce,
            DeviceScaleFactor = 2,
            HasTouch = true,
            ExtraHttpHeaders = new Dictionary<string, string> { ["x-test"] = "from-context" },
        });
        var page = await context.NewPageAsync();
        var (frame, worker) = await OpenFrameAndWorkerAsync(page);

        foreach (var seen in new[] { await ReadAsync(page), await ReadAsync(frame) })
        {
            Assert.AreEqual("Asia/Tokyo", seen.Zone);
            Assert.AreEqual("de-DE", seen.Locale);
            Assert.AreEqual("de-DE", seen.Language);
            Assert.IsTrue(seen.Dark);
            Assert.IsTrue(seen.Reduce);
            Assert.AreEqual(2, seen.Ratio);
            Assert.AreEqual(5, seen.Touch);
        }

        var inWorker = await ReadAsync(worker);
        Assert.AreEqual("Asia/Tokyo", inWorker.Zone);
        Assert.AreEqual("de-DE", inWorker.Locale);
        Assert.AreEqual("de-DE", inWorker.Language);

        await worker.EvaluateAsync<int>($"fetch('/outer?{_run}-worker').then(r => r.status)");
        await frame.EvaluateAsync<int>($"fetch('/outer?{_run}-frame').then(r => r.status)");
        foreach (var suffix in new[] { "", "-worker", "-frame" })
        {
            var request = Server.Requests.Single(r => r.Query == "?" + _run + suffix);
            Assert.AreEqual("from-context", request.Headers.GetValueOrDefault("x-test"), suffix);
            StringAssert.StartsWith(request.Headers["Accept-Language"], "de-DE", suffix);
        }

        Server.Route("/popup", "<script>window.first = [Intl.DateTimeFormat().resolvedOptions().timeZone, navigator.language, matchMedia('(prefers-color-scheme: dark)').matches].join()</script>");
        var popup = await page.RunAndWaitForPopupAsync(() => page.EvaluateAsync<object>($"window.open('{Server.Url("/popup")}') && null", default));
        await popup.WaitForLoadStateAsync();
        Assert.AreEqual("Asia/Tokyo,de-DE,true", await popup.EvaluateAsync<string>("first"));
    }

    [TestMethod]
    public async Task UserAgent_AppliesToFramesAndWorkers()
    {
        await using var context = await NewContextAsync(new() { UserAgent = "WebwrightTest/1.0" });
        var page = await context.NewPageAsync();
        var (frame, worker) = await OpenFrameAndWorkerAsync(page);

        Assert.AreEqual("WebwrightTest/1.0", (await ReadAsync(page)).Agent);
        Assert.AreEqual("WebwrightTest/1.0", (await ReadAsync(frame)).Agent);
        Assert.AreEqual("WebwrightTest/1.0", (await ReadAsync(worker)).Agent);
        await worker.EvaluateAsync<int>($"fetch('/outer?{_run}-worker').then(r => r.status)");
        await frame.EvaluateAsync<int>($"fetch('/outer?{_run}-frame').then(r => r.status)");
        foreach (var suffix in new[] { "", "-worker", "-frame" })
        {
            var request = Server.Requests.Single(r => r.Query == "?" + _run + suffix);
            Assert.AreEqual("WebwrightTest/1.0", request.Headers["User-Agent"], suffix);
        }
    }

    [TestMethod]
    public async Task LiveChanges_ReachFramesAndWorkersThatAreAlreadyThere()
    {
        var (frame, worker) = await OpenFrameAndWorkerAsync(Page);

        await Page.EmulateMediaAsync(new() { Media = Media.Print, ColorScheme = ColorScheme.Dark });
        var seen = await ReadAsync(frame);
        Assert.IsTrue(seen.Print);
        Assert.IsTrue(seen.Dark);
        await Page.EmulateMediaAsync(new() { Media = Media.NoOverride });
        seen = await ReadAsync(frame);
        Assert.IsFalse(seen.Print);
        Assert.IsTrue(seen.Dark, "what is not named is kept");

        await Page.Touchscreen.EnableAsync(maxTouchPoints: 3);
        Assert.AreEqual(3, (await ReadAsync(frame)).Touch);

        await Page.SetExtraHttpHeadersAsync(new Dictionary<string, string> { ["x-page"] = "1", ["x-both"] = "page" });
        await Context.SetExtraHttpHeadersAsync(new Dictionary<string, string> { ["x-context"] = "2", ["x-both"] = "context" });
        foreach (var (where, evaluate) in new (string, Func<string, Task<int>>)[]
        {
            ("page", e => Page.EvaluateAsync<int>(e)),
            ("frame", e => frame.EvaluateAsync<int>(e)),
            ("worker", e => worker.EvaluateAsync<int>(e)),
        })
        {
            await evaluate($"fetch('/outer?{_run}-{where}').then(r => r.status)");
            var request = Server.Requests.Single(r => r.Query == "?" + _run + "-" + where);
            Assert.AreEqual("1", request.Headers.GetValueOrDefault("x-page"), where);
            Assert.AreEqual("2", request.Headers.GetValueOrDefault("x-context"), where);
            Assert.AreEqual("page", request.Headers.GetValueOrDefault("x-both"), where);
        }

        await Context.SetOfflineAsync(true);
        Assert.IsFalse((await ReadAsync(Page)).Online);
        Assert.IsFalse((await ReadAsync(frame)).Online);
        const string Fetch = "fetch('/outer?offline', {cache: 'no-store'}).then(() => 'ok', () => 'failed')";
        Assert.AreEqual("failed", await Page.EvaluateAsync<string>(Fetch));
        Assert.AreEqual("failed", await frame.EvaluateAsync<string>(Fetch));
        Assert.AreEqual("failed", await worker.EvaluateAsync<string>(Fetch));
        await Context.SetOfflineAsync(false);
        Assert.AreEqual("ok", await frame.EvaluateAsync<string>(Fetch));
        Assert.AreEqual("ok", await worker.EvaluateAsync<string>(Fetch));
    }

    [TestMethod]
    public async Task PageNetworkConditions_ReachCrossSiteFramesAddedLater()
    {
        Server.Route("/blank", "<title>blank</title>");
        Server.Route("/inner", "inner");
        await Page.GotoAsync(Server.Url("/blank"));
        await Page.EmulateNetworkConditionsAsync(new NetworkConditions(false, 400, -1, -1));
        await Page.SetCpuThrottlingRateAsync(2);
        await Page.EvaluateAsync<object>(
            $"new Promise(r => {{ const f = document.createElement('iframe'); f.name = 'late'; f.onload = () => r(null); f.src = '{Server.CrossSiteUrl("/inner")}'; document.body.append(f); }})");
        var frame = Page.FrameByName("late")!;

        var elapsed = await frame.EvaluateAsync<double>("(async () => { const t = performance.now(); await fetch('/inner', {cache: 'no-store'}); return performance.now() - t; })()");

        Assert.IsTrue(elapsed >= 350, $"took {elapsed}ms");
    }

    [TestMethod]
    public async Task OfflineContext_FailsNavigation_AndComesBack()
    {
        Server.Route("/a", "<title>a</title>");
        await using var context = await NewContextAsync(new() { Offline = true });
        var page = await context.NewPageAsync();

        await Assert.ThrowsAsync<NavigationException>(() => page.GotoAsync(Server.Url("/a")));
        await context.SetOfflineAsync(false);
        Assert.AreEqual(200, (await page.GotoAsync(Server.Url("/a")))!.Status);
    }

    [TestMethod]
    public async Task ServiceWorkers_GetTheContextsHeadersAndTimeZone()
    {
        Server.Route("/sw.js", "self.addEventListener('activate', e => e.waitUntil(clients.claim()));", "text/javascript");
        Server.Route("/app", "<script>navigator.serviceWorker.register('/sw.js')</script>");
        await using var context = await NewContextAsync(new()
        {
            TimezoneId = "Asia/Tokyo",
            ExtraHttpHeaders = new Dictionary<string, string> { ["x-test"] = "sw" },
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(Server.Url("/app"));
        var worker = await context.WaitForServiceWorkerAsync();
        await worker.WaitForFunctionAsync("self.registration && self.registration.active");

        Assert.AreEqual("Asia/Tokyo", await worker.EvaluateAsync<string>("Intl.DateTimeFormat().resolvedOptions().timeZone"));
        await worker.EvaluateAsync<int>($"fetch('/app?{_run}').then(r => r.status)");
        Assert.AreEqual("sw", Server.Requests.Single(r => r.Query == "?" + _run).Headers.GetValueOrDefault("x-test"));

        await context.SetOfflineAsync(true);
        Assert.AreEqual("failed", await worker.EvaluateAsync<string>("fetch('/app?off').then(() => 'ok', () => 'failed')"));
    }

    [TestMethod]
    public async Task InvalidTimeZone_IsReported()
    {
        await using var context = await NewContextAsync(new() { TimezoneId = "Mars/Olympus" });

        var error = await Assert.ThrowsAsync<CdpException>(() => context.NewPageAsync());

        StringAssert.Contains(error.Message, "timezone", StringComparison.OrdinalIgnoreCase);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task DevicePreset_EmulatesAPhone_AndClicksLand(bool hasViewportTag)
    {
        var playwright = await Playwright.CreateAsync();
        var options = playwright.Devices["iPhone 13"];
        await using var context = await NewContextAsync(options);
        var page = await context.NewPageAsync();
        var tag = hasViewportTag ? "<meta name=viewport content='width=device-width'>" : string.Empty;
        Server.Route("/phone", tag + """
            <body style="margin:0"><button style="position:absolute;left:100px;top:300px;width:80px;height:40px"
              onclick="this.textContent='clicked ' + Math.round(event.clientX) + ',' + Math.round(event.clientY)">Go</button>
            """);
        await page.GotoAsync(Server.Url("/phone"));

        Assert.AreEqual(hasViewportTag ? 390 : 980, await page.EvaluateAsync<int>("innerWidth"));
        Assert.AreEqual(390, await page.EvaluateAsync<int>("screen.width"));
        Assert.AreEqual(844, await page.EvaluateAsync<int>("screen.height"));
        Assert.AreEqual(3, await page.EvaluateAsync<double>("devicePixelRatio"));
        Assert.IsTrue(await page.EvaluateAsync<bool>("'ontouchstart' in window && matchMedia('(pointer: coarse)').matches"));
        StringAssert.Contains(await page.EvaluateAsync<string>("navigator.userAgent"), "iPhone");
        await page.Locator("button").ClickAsync();
        // The page reports where it was hit; a scaled layout rounds by a pixel.
        await Expect(page.Locator("button")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("^clicked (139|140|141),(319|320|321)$"));

        // Resizing keeps the device's other properties.
        await page.SetViewportSizeAsync(new(500, 700));
        Assert.AreEqual(3, await page.EvaluateAsync<double>("devicePixelRatio"));
    }

    [TestMethod]
    public async Task UnknownDevice_And_ViewportlessMobile_AreRejected()
    {
        await using var playwright = await Playwright.CreateAsync();
        Assert.ThrowsExactly<ArgumentException>(() => playwright.Devices["Nokia 3310"]);
        await Assert.ThrowsAsync<ArgumentException>(() => Browser.NewContextAsync(new() { ViewportSize = null, IsMobile = true }));
    }

    [TestMethod]
    public async Task JavaScriptDisabled_StopsPageScripts_NotTheLibrary()
    {
        await using var context = await NewContextAsync(new() { JavaScriptEnabled = false });
        var page = await context.NewPageAsync();
        Server.Route("/inner", "<p id=p>static</p><script>p.textContent='ran'</script>");
        Server.Route("/outer", $"<p id=p>static</p><script>p.textContent='ran'</script><noscript>no script</noscript><a href='/inner'>next</a><iframe src='{Server.CrossSiteUrl("/inner")}'></iframe>");

        await page.GotoAsync(Server.Url("/outer"));

        await Expect(page.Locator("#p")).ToHaveTextAsync("static");
        await Expect(page.FrameLocator("iframe").Locator("#p")).ToHaveTextAsync("static");
        await Expect(page.Locator("noscript")).ToBeVisibleAsync();
        await Expect(page.Locator("noscript")).ToBeInViewportAsync();
        await page.GetByRole("link").ClickAsync();
        await page.WaitForUrlAsync(Server.Url("/inner"));
        await Expect(page.Locator("#p")).ToHaveTextAsync("static");
    }

    [TestMethod]
    public async Task IgnoreHttpsErrors_AppliesToPagesAndTheApiClient()
    {
        await using var tls = new TlsTestServer("<title>secure</title>");
        await Assert.ThrowsAsync<NavigationException>(() => Page.GotoAsync(tls.Url));
        await using var context = await NewContextAsync(new() { IgnoreHttpsErrors = true });
        var page = await context.NewPageAsync();

        await page.GotoAsync(tls.Url);

        Assert.AreEqual("secure", await page.TitleAsync());
        Assert.AreEqual(200, (await context.ApiRequest.GetAsync(tls.Url)).Status);
    }

    private void RequireAuthentication(string path, string body)
    {
        var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("ada:secret"));
        Server.Handle(path, c =>
        {
            if (c.Request.Headers["Authorization"] == expected)
            {
                var bytes = Encoding.UTF8.GetBytes(body);
                c.Response.ContentType = "text/html";
                c.Response.OutputStream.Write(bytes);
            }
            else
            {
                c.Response.StatusCode = 401;
                c.Response.AddHeader("WWW-Authenticate", "Basic realm=\"test\"");
            }
        });
    }

    [TestMethod]
    public async Task HttpCredentials_AnswerChallenges_ForPagesFramesAndTheApiClient()
    {
        RequireAuthentication("/private", "<title>private</title><p>welcome</p>");
        Server.Route("/outer", $"<iframe name=child src='{Server.CrossSiteUrl("/private")}'></iframe>");
        await using var context = await NewContextAsync(new() { HttpCredentials = new("ada", "secret") });
        var page = await context.NewPageAsync();

        Assert.AreEqual(200, (await page.GotoAsync(Server.Url("/private")))!.Status);
        Assert.AreEqual("private", await page.TitleAsync());
        await page.GotoAsync(Server.Url("/outer"));
        await Expect(page.FrameLocator("iframe").Locator("p")).ToHaveTextAsync("welcome");
        Assert.AreEqual(200, (await context.ApiRequest.GetAsync(Server.Url("/private"))).Status);

        // Routes work alongside.
        await page.RouteAsync("**/routed", r => r.FulfillAsync(new() { Body = "routed", ContentType = "text/html" }));
        await page.GotoAsync(Server.Url("/routed"));
        Assert.AreEqual("routed", await page.Locator("body").InnerTextAsync());
    }

    [TestMethod]
    [DataRow("ada", "wrong", null)]
    [DataRow("ada", "secret", "http://elsewhere.test")]
    public async Task HttpCredentials_WrongOrForAnotherOrigin_LeaveThe401(string user, string password, string? origin)
    {
        RequireAuthentication("/private", "no");
        await using var context = await NewContextAsync(new() { HttpCredentials = new(user, password, origin) });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(10_000);
        var statuses = new System.Collections.Concurrent.ConcurrentQueue<int>();
        // Only the requested document counts: an unrelated response, such as a favicon, is not the 401 under test.
        var privateUrl = Server.Url("/private");
        page.Response += (_, r) =>
        {
            if (r.Url == privateUrl)
            {
                statuses.Enqueue(r.Status);
            }
        };

        try
        {
            await page.GotoAsync(privateUrl);
        }
        catch (NavigationException)
        {
            // Chrome reports a cancelled or empty challenge as a failed navigation.
        }

        Assert.IsFalse(statuses.Contains(200));
        Assert.AreEqual(401, (await context.ApiRequest.GetAsync(privateUrl)).Status);
    }

    [TestMethod]
    public async Task Proxy_WithAuthentication_CarriesPagesAndTheApiClient()
    {
        await using var proxy = new ProxyTestServer("u", "p");
        await using var context = await NewContextAsync(new() { Proxy = new() { Server = proxy.Server, Username = "u", Password = "p" } });
        var page = await context.NewPageAsync();

        await page.GotoAsync("http://somewhere.test/page");

        await Expect(page.Locator("#p")).ToHaveTextAsync("through the proxy");
        var api = await context.ApiRequest.GetAsync("http://somewhere.test/api");
        Assert.AreEqual(200, api.Status);
        CollectionAssert.IsSubsetOf(new[] { "http://somewhere.test/page", "http://somewhere.test/api" }, proxy.Served.ToArray());
    }

    [TestMethod]
    public async Task BrowserWideProxy_IsUsedAndBypassed()
    {
        await using var proxy = new ProxyTestServer();
        await using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Proxy = new() { Server = proxy.Server } });
        var page = await browser.NewPageAsync();
        Server.Route("/direct", "<p id=p>direct</p>");

        await page.GotoAsync("http://somewhere.test/");
        await Expect(page.Locator("#p")).ToHaveTextAsync("through the proxy");
        await page.GotoAsync(Server.Url("/direct"));
        await Expect(page.Locator("#p")).ToHaveTextAsync("direct");
    }

    [TestMethod]
    public async Task BaseUrl_ResolvesNavigationRoutesWaitsAndAssertions()
    {
        Server.Route("/app/start", "<a href='/app/next'>next</a>");
        Server.Route("/app/next", "next");
        await using var context = await NewContextAsync(new() { BaseUrl = Server.Url("/app/") });
        var page = await context.NewPageAsync();
        var routed = 0;
        await context.RouteAsync("next", r =>
        {
            routed++;
            return r.ContinueAsync();
        });

        await page.GotoAsync("start");
        var request = await page.RunAndWaitForRequestAsync(() => page.GetByRole("link").ClickAsync(), "/app/next");

        await Expect(page).ToHaveURLAsync("/app/next");
        await page.WaitForUrlAsync("next");
        Assert.AreEqual(Server.Url("/app/next"), request.Url);
        Assert.AreEqual(1, routed);
        Assert.AreEqual("next", await (await context.ApiRequest.GetAsync("next")).TextAsync());
        await context.UnrouteAsync("next");
        await page.GotoAsync("next");
        Assert.AreEqual(1, routed);
    }

    [TestMethod]
    public async Task PermissionsAndGeolocation_CanBeGivenChangedAndTakenBack()
    {
        const string Position = "new Promise(r => navigator.geolocation.getCurrentPosition(p => r(p.coords.latitude + ',' + p.coords.longitude), e => r('error ' + e.code), {timeout: 3000, maximumAge: 0}))";
        const string State = "navigator.permissions.query({name: 'geolocation'}).then(s => s.state)";
        Server.Route("/geo", "geo");
        await using var context = await NewContextAsync(new() { Permissions = ["geolocation"], Geolocation = new(47.5, 8.5) });
        var page = await context.NewPageAsync();
        await page.GotoAsync(Server.Url("/geo"));

        Assert.AreEqual("47.5,8.5", await page.EvaluateAsync<string>(Position));
        await context.SetGeolocationAsync(new(1, 2));
        Assert.AreEqual("1,2", await page.EvaluateAsync<string>(Position));
        await page.Devices.SetGeolocationAsync(3, 4);
        Assert.AreEqual("3,4", await page.EvaluateAsync<string>(Position));
        await page.Devices.ClearGeolocationAsync();
        Assert.AreEqual("1,2", await page.EvaluateAsync<string>(Position));

        await context.ClearPermissionsAsync();
        Assert.AreNotEqual("granted", await page.EvaluateAsync<string>(State));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => context.SetGeolocationAsync(new(100, 0)));
    }

    [TestMethod]
    public async Task Geolocation_ReachesCrossSiteFrames()
    {
        const string Position = "new Promise(r => navigator.geolocation.getCurrentPosition(p => r(p.coords.latitude + ',' + p.coords.longitude), e => r('error ' + e.message), {timeout: 3000, maximumAge: 0}))";
        Server.Route("/inner", "inner");
        Server.Route("/outer", $"<iframe name=child allow=geolocation src='{Server.CrossSiteUrl("/inner?" + _run)}'></iframe>");
        await using var context = await NewContextAsync(new() { Permissions = ["geolocation"], Geolocation = new(10, 20) });
        var page = await context.NewPageAsync();
        await page.GotoAsync(Server.Url("/outer"));
        var frame = page.FrameByName("child")!;

        Assert.AreEqual("10,20", await frame.EvaluateAsync<string>(Position));
        await page.Devices.SetGeolocationAsync(30, 40);
        Assert.AreEqual("30,40", await frame.EvaluateAsync<string>(Position));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task HistoryNavigation_OverPushStateAndFragmentEntries(bool fragment)
    {
        Server.Route("/first", "<title>first</title>");
        Server.Route("/spa", "<title>spa</title>");
        await Page.GotoAsync(Server.Url("/first"));
        await Page.GotoAsync(Server.Url("/spa"));
        var second = Server.Url(fragment ? "/spa#two" : "/spa/two");
        await Page.EvaluateAsync<object>(fragment ? "location.hash = 'two'" : "history.pushState({}, '', '/spa/two')");
        await Page.WaitForUrlAsync(second);
        var options = new GotoOptions { Timeout = 5_000 };

        var back = await Page.GoBackAsync(options);
        Assert.IsTrue(back.Navigated);
        Assert.IsNull(back.Response);
        Assert.AreEqual(Server.Url("/spa"), Page.Url);

        Assert.IsTrue((await Page.GoForwardAsync(options)).Navigated);
        Assert.AreEqual(second, Page.Url);

        await Page.GoBackAsync(options);
        await Page.GoBackAsync(options);
        Assert.AreEqual("first", await Page.TitleAsync());
    }
}
