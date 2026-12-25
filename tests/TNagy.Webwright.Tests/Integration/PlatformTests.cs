using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class CdpSessionTests : BrowserTestBase
{
    [TestMethod]
    public async Task PageSession_SendsCommandsAndReceivesEvents()
    {
        Server.Route("/cdp", "<title>raw</title>");
        await Page.GotoAsync(Server.Url("/cdp"));
        await using var session = await Context.NewCDPSessionAsync(Page);
        var messages = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var all = new List<string>();
        session.EventReceived += e => all.Add(e.Method);
        using var subscription = session.On("Runtime.consoleAPICalled", p => messages.TrySetResult(p));

        await session.SendAsync("Runtime.enable");
        await Page.EvaluateAsync<bool>("(() => { console.log('over cdp'); return true; })()");

        var message = await messages.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual("over cdp", message.GetProperty("args")[0].GetProperty("value").GetString());
        var result = await session.SendAsync("Runtime.evaluate", new { expression = "document.title", returnByValue = true });
        Assert.AreEqual("raw", result.GetProperty("result").GetProperty("value").GetString());
        Assert.Contains("Runtime.consoleAPICalled", all);
        await Assert.ThrowsAsync<WebwrightException>(() => session.SendAsync("Nope.nothing"));
        Assert.HasCount(1, Context.Pages, "attaching must not look like a new page");
    }

    [TestMethod]
    public async Task PageSession_DetachesByItselfOrWithThePage()
    {
        var first = await Context.NewCDPSessionAsync(Page);
        await first.DetachAsync();
        await first.DetachAsync();
        Assert.IsTrue(first.IsDetached);
        await Assert.ThrowsExactlyAsync<TargetClosedException>(() => first.SendAsync("Runtime.enable"));
        Assert.AreEqual(2, await Page.EvaluateAsync<int>("1 + 1"), "the page's own session is unaffected");

        var second = await Context.NewCDPSessionAsync(Page);
        var detached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        second.Detached += () => detached.TrySetResult();
        await Page.CloseAsync();

        await detached.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsTrue(second.IsDetached);
    }

    [TestMethod]
    public async Task BrowserSession_ReachesBrowserDomains()
    {
        await using var session = await Browser.NewBrowserCDPSessionAsync();

        var version = await session.SendAsync("Browser.getVersion");
        var targets = await session.SendAsync("Target.getTargets");

        Assert.AreEqual(Browser.Version, version.GetProperty("product").GetString());
        Assert.IsGreaterThan(0, targets.GetProperty("targetInfos").GetArrayLength());
        Assert.HasCount(1, Context.Pages);
    }
}

[TestClass]
public sealed class SiteStorageTests : BrowserTestBase
{
    private const string Fill = """
        async () => {
          const cache = await caches.open('v1');
          await cache.put('/a.txt', new Response('alpha', { headers: { 'content-type': 'text/plain', 'x-kind': 'a' } }));
          await cache.put('/b.txt', new Response('beta'));
          await (await caches.open('v2')).put('/c.txt', new Response('gamma'));
          return true;
        }
        """;

    private async Task OpenAsync()
    {
        Server.Route("/store", "<title>store</title>");
        await Page.GotoAsync(Server.Url("/store"));
    }

    [TestMethod]
    public async Task CacheStorage_ListsReadsAndDeletes()
    {
        await OpenAsync();
        await Page.EvaluateAsync<bool>($"({Fill})()");
        var caches = Page.CacheStorage;

        CollectionAssert.AreEquivalent(new[] { "v1", "v2" }, (await caches.NamesAsync()).ToArray());
        var entries = await caches.EntriesAsync("v1");
        Assert.HasCount(2, entries);
        var a = entries.Single(e => e.Url == Server.Url("/a.txt"));
        Assert.AreEqual(200, a.Status);
        Assert.AreEqual("a", a.ResponseHeaders["x-kind"]);
        Assert.AreEqual("alpha", Encoding.UTF8.GetString(await caches.BodyAsync("v1", a.Url)));

        await caches.DeleteEntryAsync("v1", a.Url);
        Assert.HasCount(1, await caches.EntriesAsync("v1"));
        await caches.DeleteAsync("v1");
        CollectionAssert.AreEqual(new[] { "v2" }, (await caches.NamesAsync()).ToArray());
        Assert.IsFalse(await Page.EvaluateAsync<bool>("caches.has('v1')"));
        Assert.IsEmpty(await caches.EntriesAsync("v1"));
    }

    [TestMethod]
    public async Task Quota_IsReportedAndCanBeLimited()
    {
        await OpenAsync();
        await Page.EvaluateAsync<bool>($"({Fill})()");
        var usage = await Page.SiteStorage.UsageAsync();
        Assert.IsGreaterThan(0L, usage.Usage);
        Assert.IsGreaterThan(usage.Usage, usage.Quota);
        Assert.IsTrue(usage.UsageByType.ContainsKey("cache_storage"));
        Assert.IsFalse(usage.IsQuotaOverridden);

        await Page.SiteStorage.SetQuotaAsync(usage.Usage + 1000);
        var limited = await Page.SiteStorage.UsageAsync();
        Assert.IsTrue(limited.IsQuotaOverridden);
        Assert.AreEqual(usage.Usage + 1000, limited.Quota);
        var error = await Page.EvaluateAsync<string>(
            "caches.open('big').then(c => c.put('/big', new Response(new Uint8Array(5000000)))).then(() => 'stored', e => e.name)");
        Assert.AreEqual("QuotaExceededError", error);

        await Page.SiteStorage.SetQuotaAsync(null);
        Assert.IsFalse((await Page.SiteStorage.UsageAsync()).IsQuotaOverridden);
    }

    [TestMethod]
    public async Task ClearAsync_RemovesTheOriginsDataAndNoOtherOrigins()
    {
        Server.Route("/store", "<title>store</title>");
        const string write = "(() => { localStorage.k = '1'; sessionStorage.s = '1'; document.cookie = 'c=1'; return true; })()";
        const string count = "localStorage.length + sessionStorage.length + document.cookie.length";
        await Page.GotoAsync(Server.CrossSiteUrl("/store"));
        await Page.EvaluateAsync<bool>(write);
        await Page.GotoAsync(Server.Url("/store"));
        await Page.EvaluateAsync<bool>(write);
        await Page.EvaluateAsync<bool>($"({Fill})()");

        await Page.SiteStorage.ClearAsync();

        Assert.AreEqual(0, await Page.EvaluateAsync<int>(count));
        Assert.IsEmpty(await Page.CacheStorage.NamesAsync());
        await Page.GotoAsync(Server.CrossSiteUrl("/store"));
        Assert.AreEqual(5, await Page.EvaluateAsync<int>(count), "the other origin keeps its data");
    }
}

[TestClass]
public sealed class PwaTests : BrowserTestBase
{
    [TestMethod]
    public async Task Manifest_IsReadAndErrorsReported()
    {
        Server.Route("/app", "<link rel='manifest' href='/app.webmanifest'><title>app</title>");
        Server.Route("/app.webmanifest", """{ "name": "Sharp app", "display": "standalone", "start_url": "http://elsewhere.test/" }""", "application/manifest+json");
        await Page.GotoAsync(Server.Url("/app"));

        var manifest = await Page.GetManifestAsync();

        Assert.IsNotNull(manifest);
        Assert.AreEqual(Server.Url("/app.webmanifest"), manifest.Url);
        Assert.AreEqual("Sharp app", manifest.Json().GetProperty("name").GetString());
        Assert.Contains(e => e.Message.Contains("start_url", StringComparison.Ordinal), manifest.Errors);
        Server.Route("/plain", "<title>plain</title>");
        await Page.GotoAsync(Server.Url("/plain"));
        Assert.IsNull(await Page.GetManifestAsync());
    }

    [TestMethod]
    public async Task InstallabilityErrors_SayWhatIsMissing()
    {
        Server.Route("/plain", "<title>plain</title>");
        await Page.GotoAsync(Server.Url("/plain"));
        CollectionAssert.AreEquivalent(
            new[] { "in-incognito", "no-manifest" }, (await Page.GetInstallabilityErrorsAsync()).Select(e => e.Id).ToArray());

        var profile = Directory.CreateTempSubdirectory("webwright-test-").FullName;
        try
        {
            await using var playwright = await Playwright.CreateAsync();
            await using var context = await playwright.Chromium.LaunchPersistentContextAsync(profile);
            var page = context.Pages[0];
            await page.GotoAsync(Server.Url("/plain"));

            var errors = await page.GetInstallabilityErrorsAsync();

            CollectionAssert.AreEqual(new[] { "no-manifest" }, errors.Select(e => e.Id).ToArray());
        }
        finally
        {
            Directory.Delete(profile, recursive: true);
        }
    }

    [TestMethod]
    public async Task ServiceWorker_ReceivesPushAndSyncEvents()
    {
        Server.Route("/sw/index.html", "<title>sw</title>");
        Server.Route("/sw/worker.js", """
            const tell = async text => { for (const c of await clients.matchAll({ includeUncontrolled: true })) c.postMessage(text); };
            self.addEventListener('push', e => e.waitUntil(tell('push:' + e.data.text())));
            self.addEventListener('sync', e => e.waitUntil(tell('sync:' + e.tag + ':' + e.lastChance)));
            self.addEventListener('periodicsync', e => e.waitUntil(tell('periodic:' + e.tag)));
            """, "text/javascript");
        await Page.GotoAsync(Server.Url("/sw/index.html"));
        await Page.EvaluateAsync<bool>(
            "(async () => { window.got = []; navigator.serviceWorker.addEventListener('message', e => got.push(e.data)); navigator.serviceWorker.startMessages(); await navigator.serviceWorker.register('/sw/worker.js'); await navigator.serviceWorker.ready; return true; })()");
        var scope = Server.Url("/sw/");

        await Page.ServiceWorkers.DeliverPushMessageAsync(scope, "hello");
        await Page.ServiceWorkers.DispatchSyncEventAsync(scope, "outbox", lastChance: true);
        await Page.ServiceWorkers.DispatchPeriodicSyncEventAsync(scope, "news");

        await Page.WaitForFunctionAsync("window.got.length >= 3");
        var got = await Page.EvaluateAsync<string[]>("window.got");
        CollectionAssert.AreEquivalent(new[] { "push:hello", "sync:outbox:true", "periodic:news" }, got);
    }
}

[TestClass]
public sealed class FakeMediaTests
{
    private static TestServer Server = null!;
    private string _directory = null!;
    private Playwright _playwright = null!;

    [ClassInitialize]
    public static void Start(TestContext _)
    {
        Server = TestServer.Start();
        Server.Route("/media", "<video autoplay muted playsinline></video>");
    }

    [ClassCleanup]
    public static async Task Stop() => await Server.DisposeAsync();

    [TestInitialize]
    public async Task SetUp()
    {
        if (!SharedBrowser.IsAvailable)
        {
            Assert.Inconclusive("No Chrome executable found.");
        }

        _directory = Directory.CreateTempSubdirectory("webwright-test-").FullName;
        _playwright = await Playwright.CreateAsync();
    }

    [TestCleanup]
    public async Task TearDown()
    {
        if (_playwright is not null)
        {
            await _playwright.DisposeAsync();
            Directory.Delete(_directory, recursive: true);
        }
    }

    /// <summary>A short red clip, so that what the page sees can only have come from the file.</summary>
    private string RedVideo()
    {
        var path = Path.Combine(_directory, "red.y4m");
        using var file = File.Create(path);
        file.Write("YUV4MPEG2 W64 H64 F30:1 Ip A1:1 C420jpeg\n"u8);
        for (var frame = 0; frame < 10; frame++)
        {
            file.Write("FRAME\n"u8);
            file.Write(Enumerable.Repeat((byte)76, 64 * 64).ToArray());
            file.Write(Enumerable.Repeat((byte)85, 32 * 32).ToArray());
            file.Write(Enumerable.Repeat((byte)255, 32 * 32).ToArray());
        }

        return path;
    }

    private string Tone()
    {
        var path = Path.Combine(_directory, "tone.wav");
        const int rate = 44100;
        var data = new byte[rate * 2];
        for (var i = 0; i < rate; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 2), (short)(Math.Sin(i * 2 * Math.PI * 440 / rate) * 20000));
        }

        using var file = new BinaryWriter(File.Create(path));
        file.Write("RIFF"u8);
        file.Write(36 + data.Length);
        file.Write("WAVEfmt "u8);
        file.Write(16);
        file.Write((short)1);
        file.Write((short)1);
        file.Write(rate);
        file.Write(rate * 2);
        file.Write((short)2);
        file.Write((short)16);
        file.Write("data"u8);
        file.Write(data.Length);
        file.Write(data);
        return path;
    }

    // Renders audio without the machine's sound device, and without waiting for a click.
    private static void SilentOutput(BrowserTypeLaunchOptions options)
    {
        options.Args.Add("--disable-audio-output");
        options.Args.Add("--autoplay-policy=no-user-gesture-required");
    }

    [TestMethod]
    public async Task WebAudio_ReportsContextsNodesAndConnections()
    {
        var options = new BrowserTypeLaunchOptions();
        SilentOutput(options);
        var browser = await _playwright.Chromium.LaunchAsync(options);
        var page = await browser.NewPageAsync();
        await page.WebAudio.EnableAsync();

        await page.EvaluateAsync<bool>("""
            (() => {
              window.audio = new AudioContext();
              window.osc = audio.createOscillator();
              window.gain = audio.createGain();
              osc.connect(gain).connect(audio.destination);
              osc.start();
              return true;
            })()
            """);
        await WaitUntilAsync(() => page.WebAudio.Connections.Count >= 2 && page.WebAudio.Contexts.Any(c => c.State == "running"));

        var context = page.WebAudio.Contexts.Single();
        Assert.AreEqual("realtime", context.ContextType);
        var oscillator = page.WebAudio.Nodes.Single(n => n.NodeType == "Oscillator");
        var gain = page.WebAudio.Nodes.Single(n => n.NodeType == "Gain");
        Assert.Contains(new AudioNodeConnection(context.ContextId, oscillator.NodeId, gain.NodeId), page.WebAudio.Connections);
        await page.WaitForFunctionAsync("audio.currentTime > 0.1");
        Assert.IsGreaterThan(0d, (await page.WebAudio.RealtimeDataAsync(context.ContextId)).CurrentTime);

        await page.EvaluateAsync<bool>("(() => { osc.disconnect(); return true; })()");
        await WaitUntilAsync(() => !page.WebAudio.Connections.Any(c => c.SourceId == oscillator.NodeId));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(50);
        }

        Assert.IsTrue(condition());
    }

    [TestMethod]
    public async Task FakeCameraAndMicrophone_PlayTheGivenFiles()
    {
        var options = new BrowserTypeLaunchOptions { FakeMedia = new FakeMediaOptions { VideoPath = RedVideo(), AudioPath = Tone() } };
        SilentOutput(options);
        var browser = await _playwright.Chromium.LaunchAsync(options);
        var page = await browser.NewPageAsync();
        await page.GotoAsync(Server.Url("/media"));

        var labels = await page.EvaluateAsync<string[]>("""
            (async () => {
              window.stream = await navigator.mediaDevices.getUserMedia({ video: true, audio: true });
              const video = document.querySelector('video');
              video.srcObject = stream;
              await video.play();
              return stream.getTracks().map(t => t.label);
            })()
            """);
        // Chrome names fake devices so; a real one would carry its own name.
        Assert.IsNotNull(labels);
        Assert.HasCount(2, labels);
        Assert.IsTrue(labels.All(l => l.Contains("fake", StringComparison.OrdinalIgnoreCase) || l.Contains(".y4m", StringComparison.Ordinal) || l.Contains(".wav", StringComparison.Ordinal)), string.Join(", ", labels));
        await page.WaitForFunctionAsync("""
            (() => {
              const c = document.createElement('canvas').getContext('2d', { willReadFrequently: true });
              c.drawImage(document.querySelector('video'), 0, 0, 10, 10);
              const [r, g, b] = c.getImageData(5, 5, 1, 1).data;
              return r > 200 && g < 60 && b < 60;
            })()
            """);
        Assert.IsTrue(await page.EvaluateAsync<bool>("""
            (async () => {
              const audio = new AudioContext();
              await audio.resume();
              const analyser = audio.createAnalyser();
              audio.createMediaStreamSource(stream).connect(analyser);
              const samples = new Uint8Array(analyser.fftSize);
              for (let i = 0; i < 400; i++) {
                analyser.getByteTimeDomainData(samples);
                if (samples.some(s => Math.abs(s - 128) > 20)) return true;
                await new Promise(r => setTimeout(r, 50));
              }
              return false;
            })()
            """), "the microphone carries the tone");
    }

    [TestMethod]
    public async Task FakeMedia_WithoutAutoAccept_NeedsPermission()
    {
        var options = new BrowserTypeLaunchOptions { FakeMedia = new FakeMediaOptions { AutoAccept = false } };
        var browser = await _playwright.Chromium.LaunchAsync(options);
        const string ask = "navigator.mediaDevices.getUserMedia({ video: true }).then(s => s.getTracks()[0].label, e => e.name)";

        var context = await browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync(Server.Url("/media"));
        await context.GrantPermissionsAsync(["camera"]);

        StringAssert.Contains(await page.EvaluateAsync<string>(ask), "fake");
    }

    [TestMethod]
    public async Task FakeMedia_MissingFile_Throws()
    {
        var options = new BrowserTypeLaunchOptions { FakeMedia = new FakeMediaOptions { VideoPath = Path.Combine(_directory, "none.y4m") } };

        await Assert.ThrowsExactlyAsync<FileNotFoundException>(() => _playwright.Chromium.LaunchAsync(options));
    }
}

[TestClass]
public sealed class BrowserUiAndMediaTests : BrowserTestBase
{
    [TestMethod]
    public async Task FedCm_DialogCanBeAnsweredAndDismissed()
    {
        var idp = Server.Url("/fedcm/config.json");
        Server.Route("/.well-known/web-identity", $$"""{ "provider_urls": ["{{idp}}"] }""", "application/json");
        Server.Route("/fedcm/config.json", """{ "accounts_endpoint": "/fedcm/accounts", "id_assertion_endpoint": "/fedcm/token", "login_url": "/fedcm/login" }""", "application/json");
        Server.Route("/fedcm/accounts", """{ "accounts": [ { "id": "1", "email": "ann@example.test", "name": "Ann" }, { "id": "2", "email": "bo@example.test", "name": "Bo" } ] }""", "application/json");
        Server.Handle("/fedcm/token", context =>
        {
            context.Response.ContentType = "application/json";
            context.Response.AddHeader("Access-Control-Allow-Origin", context.Request.Headers["Origin"]!);
            context.Response.AddHeader("Access-Control-Allow-Credentials", "true");
            context.Response.OutputStream.Write("""{ "token": "signed-in" }"""u8);
        });
        Server.Route("/rp", "<title>rp</title>");
        await Page.GotoAsync(Server.CrossSiteUrl("/rp"));
        await Page.FedCm.EnableAsync();
        var ask = $"window.result = null; navigator.credentials.get({{ identity: {{ providers: [{{ configURL: '{idp}', clientId: 'rp' }}] }} }}).then(c => result = c.token, e => result = e.name); true";

        await Page.EvaluateAsync<bool>($"eval({JsonSerializer.Serialize(ask)})");
        var dialog = await Page.FedCm.WaitForDialogAsync();
        Assert.AreEqual("AccountChooser", dialog.Type);
        CollectionAssert.AreEqual(new[] { "Ann", "Bo" }, dialog.Accounts.Select(a => a.Name).ToArray());
        await dialog.SelectAccountAsync(1);
        await Page.WaitForFunctionAsync("window.result === 'signed-in'");
        Assert.Contains(r => r.Path == "/fedcm/token" && r.Body.Contains("account_id=2", StringComparison.Ordinal), Server.Requests);

        await Page.FedCm.ResetCooldownAsync();
        await Page.ReloadAsync();
        await Page.EvaluateAsync<bool>($"navigator.credentials.preventSilentAccess().then(() => eval({JsonSerializer.Serialize(ask)}))");
        await (await Page.FedCm.WaitForDialogAsync()).DismissAsync();
        await Page.WaitForFunctionAsync("window.result && window.result.endsWith('Error')");
    }

    [TestMethod]
    public async Task Autofill_FillsCardAndAddressForms()
    {
        Server.Route("/forms", """
            <form><input id="cc" autocomplete="cc-name"><input id="num" autocomplete="cc-number"><input id="month" autocomplete="cc-exp-month">
            <input id="year" autocomplete="cc-exp-year"></form>
            <form><input id="name" autocomplete="name"><input id="city" autocomplete="address-level2"><input id="zip" autocomplete="postal-code">
            <input id="email" autocomplete="email"></form>
            """);
        await Page.GotoAsync(Server.Url("/forms"));
        const string values = "[...document.querySelectorAll('input')].map(i => i.value).join('|')";

        await Page.Locator("#num").AutofillAsync(new AutofillCard("4111111111111111", "Test Person", "12", "2030", "123"));
        await Page.WaitForFunctionAsync($"{values} === 'Test Person|4111111111111111|12|2030||||'");

        await Page.Locator("#name").AutofillAsync(
            new AutofillAddress { FullName = "Ann Example", City = "Springfield", Zip = "12345", Country = "US", Email = "ann@example.test" });
        await Page.WaitForFunctionAsync($"{values}.endsWith('|Ann Example|Springfield|12345|ann@example.test')");
    }

    [TestMethod]
    public async Task Animations_CanBeFrozenSeekedAndSpedUp()
    {
        await SetHtmlAsync("<div id='box' style='width:10px;height:10px'></div>");
        await Page.Animations.EnableAsync();
        var started = new TaskCompletionSource<AnimationInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Animations.Started += a => started.TrySetResult(a);

        await Page.EvaluateAsync<bool>(
            "(() => { document.getElementById('box').animate([{ marginLeft: '0px' }, { marginLeft: '100px' }], { duration: 100000, id: 'slide' }); return true; })()");
        var animation = await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual("WebAnimation", animation.Type);
        Assert.AreEqual(100000, animation.Duration);
        Assert.Contains(animation.Id, Page.Animations.All.Select(a => a.Id));

        await Page.Animations.SetPausedAsync(animation.Id, true);
        await Page.Animations.SeekAsync(animation.Id, 50000);
        // The interpolated value can be a fraction of a pixel (49.99px), so compare with a tolerance, not the exact string.
        await Page.WaitForFunctionAsync("Math.abs(parseFloat(getComputedStyle(document.getElementById('box')).marginLeft) - 50) < 0.5");

        await Page.Animations.SetPausedAsync(animation.Id, false);
        await Page.Animations.SetPlaybackRateAsync(1000);
        await Page.WaitForFunctionAsync("document.getElementById('box').getAnimations().length === 0", new WaitForFunctionOptions { Timeout = 10_000 });
    }
}

[TestClass]
public sealed class ProfileCleanupTests
{
    private Playwright _playwright = null!;

    [TestInitialize]
    public async Task SetUp()
    {
        if (!SharedBrowser.IsAvailable)
        {
            Assert.Inconclusive("No Chrome executable found.");
        }

        _playwright = await Playwright.CreateAsync();
    }

    [TestCleanup]
    public async Task TearDown()
    {
        if (_playwright is not null)
        {
            await _playwright.DisposeAsync();
        }
    }

    private static async Task<string> ProfileOfAsync(Browser browser)
    {
        await using var session = await browser.NewBrowserCDPSessionAsync();
        var result = await session.SendAsync("Browser.getBrowserCommandLine");
        return result.GetProperty("arguments").EnumerateArray().Select(a => a.GetString()!)
            .Single(a => a.StartsWith("--user-data-dir=", StringComparison.Ordinal))["--user-data-dir=".Length..];
    }

    [TestMethod]
    public async Task ClosingAfterTheBrowserDied_StillDeletesTheProfile()
    {
        // The command line is only reported with this switch.
        var options = new BrowserTypeLaunchOptions();
        options.Args.Add("--enable-automation");
        var browser = await _playwright.Chromium.LaunchAsync(options);
        var profile = await ProfileOfAsync(browser);
        Assert.IsTrue(Directory.Exists(profile));
        var disconnects = 0;
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        browser.Disconnected += (_, _) =>
        {
            Interlocked.Increment(ref disconnects);
            disconnected.TrySetResult();
        };

        await using (var session = await browser.NewBrowserCDPSessionAsync())
        {
            await Assert.ThrowsAsync<WebwrightException>(() => session.SendAsync("Browser.crash"));
        }

        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await browser.CloseAsync();

        Assert.IsFalse(Directory.Exists(profile), profile);
        Assert.AreEqual(1, disconnects);
    }

    [TestMethod]
    public async Task FailedLaunch_DeletesTheProfile()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Uses a shell script in place of the browser.");
            return;
        }

        var directory = Directory.CreateTempSubdirectory("webwright-test-").FullName;
        try
        {
            // A "browser" that writes into its profile and fails.
            var script = Path.Combine(directory, "browser.sh");
            var record = Path.Combine(directory, "profile.txt");
            File.WriteAllText(script, $$"""
                #!/bin/sh
                for a in "$@"; do case "$a" in --user-data-dir=*) p="${a#--user-data-dir=}";; esac; done
                mkdir -p "$p/Default" && echo "$p" > "{{record}}"
                exit 1
                """.ReplaceLineEndings("\n"));
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            await Assert.ThrowsExactlyAsync<BrowserLaunchException>(
                () => _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { ExecutablePath = script }));

            var profile = File.ReadAllText(record).Trim();
            StringAssert.Contains(profile, "webwright-");
            Assert.IsFalse(Directory.Exists(profile), profile);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
