using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class NetworkAndTracingParityTests : BrowserTestBase
{
    [TestMethod]
    public async Task VideoPathAsync_WaitsForTheRecordingAndReturnsItsPath()
    {
        var directory = Path.Combine(Path.GetTempPath(), "webwright-video-path-" + Guid.NewGuid().ToString("N"));
        try
        {
            Server.Route("/video", "<title>video</title>");
            await using var context = await Browser.NewContextAsync(new() { RecordVideoDir = directory });
            var page = await context.NewPageAsync();
            await page.GotoAsync(Server.Url("/video"));
            await page.CloseAsync();

            var path = await page.Video!.PathAsync();

            Assert.AreEqual(page.Video.Path, path);
            Assert.IsTrue(File.Exists(path));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [TestMethod]
    public async Task TracingChunksAndHar_WriteTheirFiles()
    {
        var directory = Path.Combine(Path.GetTempPath(), "webwright-chunks-" + Guid.NewGuid().ToString("N"));
        try
        {
            Server.Route("/chunk", "<title>chunk</title>");
            var chunk = Path.Combine(directory, "chunk.html");
            var har = Path.Combine(directory, "network.har");

            await Context.Tracing.StartChunkAsync(new ContextTracingOptions { Title = "chunk" });
            await Page.GotoAsync(Server.Url("/chunk"));
            await Context.Tracing.StopChunkAsync(chunk);

            await Context.Tracing.StartHarAsync(har);
            await Page.GotoAsync(Server.Url("/chunk"));
            await Context.Tracing.StopHarAsync();

            Assert.IsTrue(File.Exists(chunk));
            StringAssert.Contains(await File.ReadAllTextAsync(har), "\"log\"");
            StringAssert.Contains(await File.ReadAllTextAsync(har), Server.Url("/chunk"));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [TestMethod]
    public async Task WebSocketWaits_FindFramesByDirection()
    {
        var socket = await Page.RunAndWaitForWebSocketAsync(() => Page.EvaluateAsync<int>(
            $"(() => {{ window.ws = new WebSocket('{Server.WebSocketUrl("/echo")}'); ws.onopen = () => ws.send('hello'); return 0; }})()"));

        var received = await socket.WaitForFrameReceivedAsync(f => f.Text == "hello", timeout: 10_000);
        Assert.AreEqual("hello", received.Text);

        var sent = await socket.RunAndWaitForFrameSentAsync(
            () => Page.EvaluateAsync<int>("(window.ws.send('bye'), 0)"),
            f => f.Text == "bye",
            timeout: 10_000);
        Assert.IsTrue(sent.Sent);

        var sentAgain = await socket.WaitForFrameSentAsync(f => f.Text == "bye", timeout: 10_000);
        Assert.AreEqual("bye", sentAgain.Text);
    }

    [TestMethod]
    public async Task ResponseDetails_HeadersAddressAndVersion()
    {
        Server.Route("/details", "<title>details</title>");

        var response = await Page.GotoAsync(Server.Url("/details"));

        Assert.IsNotNull(response);
        StringAssert.Contains((await response.HeaderValueAsync("content-type"))!, "text/html");
        Assert.IsNull(await response.HeaderValueAsync("x-never-sent"));
        CollectionAssert.AreEqual(
            new[] { await response.HeaderValueAsync("content-type") },
            (await response.HeaderValuesAsync("content-type")).ToArray());
        Assert.IsTrue((await response.HeadersArrayAsync()).Any(h => h.Name.Equals("content-type", StringComparison.OrdinalIgnoreCase)));
        Assert.IsFalse(string.IsNullOrEmpty(await response.HttpVersionAsync()));
        Assert.IsTrue((await response.ServerAddrAsync())?.Port > 0);
        Assert.IsNull(await response.SecurityDetailsAsync(), "a plain HTTP response has no TLS details");
        Assert.AreSame(response, response.Request.ExistingResponse());
        Assert.IsNull(response.Request.PostDataBuffer);
        Assert.IsNull(response.Request.PostDataJSON());
        var url = Server.Url("/details-fetch");
        Server.Route("/details-fetch", "<title>fetched</title>");
        await Page.EvaluateAsync<int>($"fetch('{url}', {{ headers: {{ 'x-probe': 'yes' }} }}).then(() => 0)");
        var request = (await Page.RequestsAsync()).Last(r => r.Url == url);
        Assert.AreEqual("yes", await request.HeaderValueAsync("x-probe"));
        Assert.IsTrue((await request.HeadersArrayAsync()).Any(h => h.Name == "x-probe" && h.Value == "yes"));
    }

    [TestMethod]
    public async Task DialogPage_IsTheOwningPage()
    {
        var dialogs = new TaskCompletionSource<Dialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Dialog += (_, dialog) => dialogs.TrySetResult(dialog);

        await Page.EvaluateAsync<object>("setTimeout(() => alert('owned'), 0)");
        var dialog = await dialogs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.AreSame(Page, dialog.Page);
        await dialog.AcceptAsync();
    }

    [TestMethod]
    public async Task LocatorNormalizeAndHighlight()
    {
        await SetHtmlAsync("<button id=\"go\">Go</button>");
        var locator = Page.Locator("#go");

        Assert.AreSame(locator, await locator.NormalizeAsync());

        await using (var highlight = await locator.HighlightAsync())
        {
            Assert.IsNotNull(highlight);
            Assert.IsTrue(await locator.IsVisibleAsync());
        }
    }
}
