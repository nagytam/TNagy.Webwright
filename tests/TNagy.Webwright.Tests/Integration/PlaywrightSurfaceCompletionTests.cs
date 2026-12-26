using System.Text.Json;
using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Playwright members for the remaining surface gaps: element waits, request timing and sizes, CDP session
/// events, console arguments, HAR routing by Playwright's name, page-level tracing, and context options.</summary>
[TestClass]
public class PlaywrightSurfaceCompletionTests : BrowserTestBase
{
    [TestMethod]
    public async Task ElementHandle_WaitForSelectorAsync_ReturnsWhenTheChildAppears()
    {
        await SetHtmlAsync("<div id='host'></div>");
        await using var host = (await Page.QuerySelectorAsync("#host"))!;
        await Page.EvaluateAsync<object>("setTimeout(() => document.getElementById('host').innerHTML = '<span class=late>hi</span>', 100)");

        var found = await host.WaitForSelectorAsync(".late", new WaitForOptions { Timeout = 5_000 });

        Assert.IsNotNull(found);
        Assert.AreEqual("hi", await found.TextContentAsync());
        await found.DisposeAsync();
    }

    [TestMethod]
    public async Task ElementHandle_WaitForSelectorAsync_HiddenAndDetachedReturnNull()
    {
        await SetHtmlAsync("<div id='host'><span class='shown' style='display:none'>x</span></div>");
        await using var host = (await Page.QuerySelectorAsync("#host"))!;

        Assert.IsNull(await host.WaitForSelectorAsync(".shown", new WaitForOptions { State = WaitForState.Hidden, Timeout = 2_000 }));
        Assert.IsNull(await host.WaitForSelectorAsync(".missing", new WaitForOptions { State = WaitForState.Detached, Timeout = 2_000 }));
    }

    [TestMethod]
    public async Task ElementHandle_WaitForSelectorAsync_TimesOutWhenTheChildNeverAppears()
    {
        await SetHtmlAsync("<div id='host'></div>");
        await using var host = (await Page.QuerySelectorAsync("#host"))!;

        await Assert.ThrowsAsync<TimeoutException>(() => host.WaitForSelectorAsync(".never", new WaitForOptions { Timeout = 300 }));
    }

    [TestMethod]
    public async Task ElementHandle_WaitForElementStateAsync_ReachesEnabledAndEditable()
    {
        await SetHtmlAsync("<input id='box' disabled readonly>");
        await using var box = (await Page.QuerySelectorAsync("#box"))!;
        await Page.EvaluateAsync<object>("setTimeout(() => { const b = document.getElementById('box'); b.disabled = false; b.readOnly = false; }, 100)");

        await box.WaitForElementStateAsync(ElementState.Enabled, new WaitForElementStateOptions { Timeout = 5_000 });
        await box.WaitForElementStateAsync(ElementState.Editable, new WaitForElementStateOptions { Timeout = 5_000 });
        await box.WaitForElementStateAsync(ElementState.Visible, new WaitForElementStateOptions { Timeout = 5_000 });
    }

    [TestMethod]
    public async Task ElementHandle_WaitForElementStateAsync_HiddenStableAndTimeout()
    {
        await SetHtmlAsync("<button id='gone' style='display:none'>x</button><div id='still'>y</div>");
        await using var gone = (await Page.QuerySelectorAsync("#gone"))!;
        await using var still = (await Page.QuerySelectorAsync("#still"))!;

        await gone.WaitForElementStateAsync(ElementState.Hidden, new WaitForElementStateOptions { Timeout = 2_000 });
        await still.WaitForElementStateAsync(ElementState.Stable, new WaitForElementStateOptions { Timeout = 2_000 });
        await Assert.ThrowsAsync<TimeoutException>(() => gone.WaitForElementStateAsync(ElementState.Visible, new WaitForElementStateOptions { Timeout = 300 }));
    }

    [TestMethod]
    public async Task Request_TimingAndSizes_DescribeTheRequest()
    {
        Server.Route("/timing-home", "<p>home</p>");
        Server.Route("/timing-api", "payload-bytes-here");
        await Page.GotoAsync(Server.Url("/timing-home"));

        var request = await Page.RunAndWaitForRequestFinishedAsync(
            () => Page.EvaluateAsync<object>("fetch('/timing-api', { method: 'POST', body: 'hello' }).then(r => r.text())"),
            r => r.Url.EndsWith("/timing-api", StringComparison.Ordinal),
            10_000);

        var timing = request.Timing;
        Assert.IsTrue(timing.StartTime > 0);
        Assert.IsTrue(timing.ResponseStart >= 0);
        Assert.IsTrue(timing.ResponseEnd >= timing.ResponseStart);

        var sizes = await request.SizesAsync();
        Assert.AreEqual(5L, sizes.RequestBodySize);
        Assert.IsTrue(sizes.RequestHeadersSize > 0);
        Assert.IsTrue(sizes.ResponseHeadersSize > 0);
        Assert.IsTrue(sizes.ResponseBodySize >= 0);
    }

    [TestMethod]
    public async Task CDPSession_EventAndAnyEvent_ReceiveTheNamedEvent()
    {
        var session = await Context.NewCDPSessionAsync(Page);
        var named = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var anyCount = 0;
        session.Event("Runtime.consoleAPICalled").OnEvent += (_, parameters) => named.TrySetResult(parameters);
        session.AnyEvent += (_, _) => Interlocked.Increment(ref anyCount);
        await session.SendAsync("Runtime.enable");

        await Page.EvaluateAsync<object>("console.log('via-cdp')");
        var parameters = await named.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.AreEqual("log", parameters.GetProperty("type").GetString());
        Assert.IsTrue(Volatile.Read(ref anyCount) > 0);
        await session.DetachAsync();
    }

    [TestMethod]
    public async Task CDPSession_Close_IsRaisedWhenTheSessionEnds()
    {
        var session = await Context.NewCDPSessionAsync(Page);
        var closed = new TaskCompletionSource<CDPSession>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Close += (_, s) => closed.TrySetResult(s);

        await session.DetachAsync();

        Assert.AreSame(session, await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [TestMethod]
    public async Task ConsoleMessage_Args_AreHandlesToTheArguments()
    {
        await SetHtmlAsync("<p>console</p>");

        var message = await Page.RunAndWaitForConsoleMessageAsync(
            () => Page.EvaluateAsync<object>("console.log('args-test', 42)"),
            m => m.Text.StartsWith("args-test", StringComparison.Ordinal),
            10_000);

        Assert.AreEqual(2, message.Args.Count);
        Assert.AreEqual(42, await message.Args[1].JsonValueAsync<int>());
        Assert.IsNull(message.Worker);
    }

    [TestMethod]
    public async Task Page_RouteFromHARAsync_ServesTheRecordedResponse()
    {
        Server.Route("/har-home", "<p>home</p>");
        await Page.GotoAsync(Server.Url("/har-home"));
        var url = Server.Url("/har-target");
        var path = Path.Combine(Path.GetTempPath(), $"webwright-{Guid.NewGuid():N}.har");
        try
        {
            const string har = """
{"log":{"version":"1.2","entries":[{"request":{"method":"GET","url":"URL_HERE"},"response":{"status":200,"headers":[{"name":"Content-Type","value":"text/plain"}],"content":{"text":"from har","mimeType":"text/plain"}}}]}}
""";
            await File.WriteAllTextAsync(path, har.Replace("URL_HERE", url));

            await Page.RouteFromHARAsync(path);
            var body = await Page.EvaluateAsync<string>("fetch('/har-target').then(r => r.text())");

            Assert.AreEqual("from har", body);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task Page_Tracing_ChunksAndGroupsDelegateToTheContext()
    {
        await SetHtmlAsync("<p>trace</p>");

        await Page.Tracing.StartChunkAsync();
        await using (await Page.Tracing.GroupAsync("step"))
        {
            await Page.EvaluateAsync<object>("1 + 1");
        }

        await Page.Tracing.StopChunkAsync();
    }

    [TestMethod]
    public async Task PageAssertions_ToMatchAriaSnapshotAsync_MatchesThePageTree()
    {
        await SetHtmlAsync("<button>Save</button>");

        await Expect(Page).ToMatchAriaSnapshotAsync("- document\n  - button \"Save\"", 5_000);
        await Assert.ThrowsAsync<AssertionException>(() => Expect(Page).ToMatchAriaSnapshotAsync("- document\n  - button \"Cancel\"", 300));
    }

    [TestMethod]
    public async Task Page_WaitForLoadStateAsync_AcceptsLoadState()
    {
        await SetHtmlAsync("<p>loaded</p>");

        await Page.WaitForLoadStateAsync(LoadState.Load, 5_000);
        await Page.WaitForLoadStateAsync(LoadState.DOMContentLoaded, 5_000);
    }

    [TestMethod]
    public async Task Screencast_PathWithAnUnsupportedExtension_Throws()
    {
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Page.Screencast.StartAsync(new ScreencastStartOptions { Path = "capture.avi" }));
    }

    [TestMethod]
    public async Task Screencast_WebmWithoutFfmpeg_ThrowsBeforeCapturing()
    {
        var previous = Environment.GetEnvironmentVariable("WEBWRIGHT_FFMPEG");
        Environment.SetEnvironmentVariable("WEBWRIGHT_FFMPEG", Path.Combine(Path.GetTempPath(), "no-such-ffmpeg-" + Guid.NewGuid().ToString("N")));
        try
        {
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                Page.Screencast.StartAsync(new ScreencastStartOptions { Path = "capture.webm" }));
        }
        finally
        {
            Environment.SetEnvironmentVariable("WEBWRIGHT_FFMPEG", previous);
        }
    }

    [TestMethod]
    public async Task Context_BypassCSP_RunsScriptsThatAPolicyBlocks()
    {
        const string html = "<meta http-equiv='Content-Security-Policy' content=\"script-src 'none'\"><script>window.ran = 'yes';</script>";
        var bypassing = await Browser.NewContextAsync(new BrowserNewContextOptions { BypassCSP = true });
        try
        {
            var page = await bypassing.NewPageAsync();
            await page.SetContentAsync(html);
            Assert.AreEqual("yes", await page.EvaluateAsync<string>("window.ran"));
        }
        finally
        {
            await bypassing.CloseAsync();
        }

        await SetHtmlAsync(html);
        Assert.IsNull(await Page.EvaluateAsync<string>("window.ran"));
    }

    [TestMethod]
    public async Task Context_Contrast_SetsThePreferContrastFeature()
    {
        var context = await Browser.NewContextAsync(new BrowserNewContextOptions { Contrast = Contrast.More });
        try
        {
            var page = await context.NewPageAsync();
            await page.SetContentAsync("<p>x</p>");

            Assert.IsTrue(await page.EvaluateAsync<bool>("matchMedia('(prefers-contrast: more)').matches"));
        }
        finally
        {
            await context.CloseAsync();
        }
    }

    [TestMethod]
    public async Task Context_RecordHar_WritesTheFileWhenTheContextCloses()
    {
        Server.Route("/record-har", "<p>recorded</p>");
        var path = Path.Combine(Path.GetTempPath(), $"webwright-{Guid.NewGuid():N}.har");
        try
        {
            var context = await Browser.NewContextAsync(new BrowserNewContextOptions { RecordHar = new RecordHarOptions { Path = path } });
            var page = await context.NewPageAsync();
            await page.GotoAsync(Server.Url("/record-har"));
            await context.CloseAsync();

            var text = await File.ReadAllTextAsync(path);
            StringAssert.Contains(text, "/record-har");
        }
        finally
        {
            File.Delete(path);
        }
    }
}

/// <summary>Launch options that change the browser's command line. No browser is started.</summary>
[TestClass]
public class PlaywrightSurfaceOptionTests
{
    [TestMethod]
    public void IgnoreDefaultArgs_LeavesOutTheNamedFlag()
    {
        var arguments = BrowserType.BuildArguments(
            new BrowserTypeLaunchOptions { IgnoreDefaultArgs = ["--disable-sync"] }, "/tmp/profile");

        Assert.IsFalse(arguments.Contains("--disable-sync"));
        Assert.IsTrue(arguments.Contains("--disable-extensions"));
    }

    [TestMethod]
    public void IgnoreAllDefaultArgs_KeepsOnlyWhatTheLibraryNeedsAndTheUserAsked()
    {
        var arguments = BrowserType.BuildArguments(
            new BrowserTypeLaunchOptions { IgnoreAllDefaultArgs = true, Args = { "--user-flag" } }, "/tmp/profile");

        Assert.IsFalse(arguments.Contains("--disable-sync"));
        Assert.IsTrue(arguments.Contains("--remote-debugging-port=0"));
        Assert.IsTrue(arguments.Contains("--user-flag"));
    }
}
