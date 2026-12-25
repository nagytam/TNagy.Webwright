using System.Text.Json;
using System.Text.RegularExpressions;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed partial class TracingTests : BrowserTestBase
{
    private string _path = null!;

    [TestInitialize]
    public void Setup()
    {
        _path = Path.Combine(Path.GetTempPath(), $"webwright-trace-{Guid.NewGuid():N}.html");
        Server.Route("/t/form", """
            <title>form</title><style>h1{color:rgb(1, 2, 3)}</style><h1>Sign in</h1>
            <label>User <input id=user></label>
            <label>Password <input id=pass type=password value=preset-secret></label>
            <label><input type=checkbox id=keep> Keep</label>
            <button onclick="console.log('clicked <b>'); fetch('/t/data', {headers: {'x-probe': '</script><script>window.pwned=1</script>'}})">Go</button>
            """);
        Server.Route("/t/data", "{}", "application/json");
    }

    [TestCleanup]
    public void Remove() => File.Delete(_path);

    private JsonElement Read()
    {
        var json = DataBlock().Match(File.ReadAllText(_path)).Groups[1].Value;
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static List<JsonElement> Actions(JsonElement trace) => trace.GetProperty("actions").EnumerateArray().ToList();

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [TestMethod]
    public async Task TraceRecordsActionsNetworkConsoleScreenshotsAndSnapshots()
    {
        await Context.Tracing.StartAsync(new ContextTracingOptions { Title = "<My> trace" });
        await Page.GotoAsync(Server.Url("/t/form"));
        await Page.GetByLabel("User").FillAsync("ann");
        var response = Page.WaitForResponseAsync("**/t/data");
        await Page.GetByRole("button", new() { Name = "Go" }).ClickAsync();
        await response;
        await Assertions.Expect(Page).ToHaveTitleAsync("form");
        await Assertions.Expect(Page.Locator("h1")).ToHaveTextAsync("Sign in");
        await Assert.ThrowsExactlyAsync<WebwrightTimeoutException>(() => Page.Locator("#missing").ClickAsync(new() { Timeout = 300 }));
        await Context.Tracing.StopAsync(_path);

        var trace = Read();
        var actions = Actions(trace);
        CollectionAssert.AreEqual(
            new[] { "goto", "fill", "click", "expect toHaveTitle(\"form\")", "expect toHaveText", "click" },
            actions.Select(a => Text(a, "name")).ToArray());
        Assert.AreEqual("ann", Text(actions[1], "value"));
        StringAssert.Contains(Text(actions[^1], "error")!, "Timeout 300ms");
        Assert.IsNull(Text(actions[2], "error"));

        var snapshot = trace.GetProperty("snapshots")[actions[0].GetProperty("snapshot").GetInt32()].GetString()!;
        StringAssert.Contains(snapshot, "Sign in");
        StringAssert.Contains(snapshot, "rgb(1, 2, 3)");
        Assert.IsFalse(snapshot.Contains("onclick", StringComparison.Ordinal), snapshot);

        var frame = trace.GetProperty("frames")[0].GetProperty("data").GetString()!;
        CollectionAssert.AreEqual(new byte[] { 0xFF, 0xD8 }, Convert.FromBase64String(frame)[..2]);

        var request = trace.GetProperty("network").EnumerateArray().Single(r => Text(r, "url")!.EndsWith("/t/data", StringComparison.Ordinal));
        Assert.AreEqual(200, request.GetProperty("status").GetInt32());
        Assert.IsTrue(trace.GetProperty("console").EnumerateArray().Any(c => Text(c, "text") == "clicked <b>"));
    }

    [TestMethod]
    public async Task PasswordsAreNotInTheTrace()
    {
        await Page.GotoAsync(Server.Url("/t/form"));
        await Context.Tracing.StartAsync();
        var password = Page.Locator("#pass");
        await password.FillAsync("hunter2-secret");

        // Shown in clear, with the value mirrored to the attribute as UI frameworks do.
        await password.EvaluateAsync<bool>("el => { el.type = 'text'; el.setAttribute('value', el.value); return true }");
        await password.PressAsync("q");
        await password.PressAsync("Enter");
        await password.PressSequentiallyAsync("typed-secret");
        await Assert.ThrowsExactlyAsync<AssertionException>(() => Assertions.Expect(password).ToHaveValueAsync("expected-secret", timeout: 300));
        await Context.Tracing.StopAsync(_path);

        var html = File.ReadAllText(_path);
        foreach (var secret in new[] { "hunter2-secret", "typed-secret", "expected-secret", "preset-secret", "press q" })
        {
            Assert.IsFalse(html.Contains(secret, StringComparison.Ordinal), secret);
        }

        var actions = Actions(Read());
        CollectionAssert.AreEqual(new[] { "***", null, "***", "Enter", "***", null }, actions.Select(a => Text(a, "value")).ToArray());
    }

    [TestMethod]
    public async Task ViewerShowsTheTraceWithoutRunningRecordedContent()
    {
        await Context.Tracing.StartAsync();
        await Page.GotoAsync(Server.Url("/t/form"));
        var response = Page.WaitForResponseAsync("**/t/data");
        await Page.Locator("button").ClickAsync();
        await response;
        await Page.SetContentAsync("<title>x</title><img src=x onerror='window.pwned=1'><p>&lt;/script&gt;<script>/*</script>");
        await Page.Locator("img").CountAsync();
        await Page.Locator("p").TextContentAsync();
        await Context.Tracing.StopAsync(_path);

        var viewer = await Context.NewPageAsync();
        var requests = new List<string>();
        Context.Request += (_, r) => { lock (requests) { requests.Add(r.Url); } };
        await viewer.GotoAsync(new Uri(_path).AbsoluteUri);
        await Assertions.Expect(viewer.Locator("#title")).ToHaveTextAsync("TNagy.Webwright trace");
        await viewer.GetByText("goto", exact: true).ClickAsync();
        await Assertions.Expect(viewer.Locator("#detail img").First).ToBeVisibleAsync();
        await Assertions.Expect(viewer.FrameLocator("#detail iframe").Locator("h1")).ToHaveTextAsync("Sign in");
        await viewer.GetByRole("button", new() { Name = "Network" }).ClickAsync();
        await viewer.GetByText("/t/data").ClickAsync();
        await Assertions.Expect(viewer.Locator("#detail pre")).ToContainTextAsync("<script>window.pwned=1</script>");
        await viewer.GetByRole("button", new() { Name = "Console" }).ClickAsync();
        await Assertions.Expect(viewer.Locator("#detail")).ToContainTextAsync("clicked <b>");
        Assert.IsNull(await viewer.EvaluateAsync<int?>("window.pwned"));
        lock (requests)
        {
            Assert.IsTrue(requests.All(u => u.StartsWith("file:", StringComparison.Ordinal) || u.StartsWith("data:", StringComparison.Ordinal)), string.Join(", ", requests));
        }
    }

    [TestMethod]
    public async Task TraceFollowsNewPagesAndCanBeDiscarded()
    {
        await Context.Tracing.StartAsync(new ContextTracingOptions { Snapshots = false });
        await Assert.ThrowsExactlyAsync<WebwrightException>(() => Context.Tracing.StartAsync());
        var second = await Context.NewPageAsync();
        await second.GotoAsync(Server.Url("/t/form"));
        await Context.Tracing.StopAsync(_path);
        var trace = Read();
        Assert.AreEqual(0, trace.GetProperty("snapshots").GetArrayLength());
        var page = Text(Actions(trace).Single(), "page");
        Assert.IsTrue(trace.GetProperty("frames").EnumerateArray().Any(f => Text(f, "page") == page));

        await Context.Tracing.StartAsync();
        await Context.Tracing.StopAsync();
        Assert.IsFalse(Context.Tracing.IsRecording);
        await Assert.ThrowsExactlyAsync<WebwrightException>(() => Context.Tracing.StopAsync());
    }

    [TestMethod]
    public async Task TraceSharesTheScreencastWithVideo()
    {
        var directory = Path.Combine(Path.GetTempPath(), "webwright-trace-video-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using var context = await Browser.NewContextAsync(new() { RecordVideoDir = directory });
            var page = await context.NewPageAsync();
            await context.Tracing.StartAsync();
            await page.GotoAsync(Server.Url("/t/form"));
            await context.Tracing.StopAsync(_path);
            var before = new FileInfo(page.Video!.Path).Length;

            // The recording goes on after the trace has stopped.
            for (var i = 0; i < 5; i++)
            {
                await page.EvaluateAsync<string>($"document.body.style.background = 'rgb({i * 40},0,0)'");
                await Task.Delay(150);
            }

            await page.CloseAsync();
            Assert.IsTrue(new FileInfo(page.Video.Path).Length > before + 2000);
            Assert.IsTrue(Read().GetProperty("frames").GetArrayLength() > 0);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [GeneratedRegex("<script type=\"application/json\" id=\"trace\">(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex DataBlock();
}
