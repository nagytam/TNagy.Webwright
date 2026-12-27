using System.Text;
using System.Text.Json;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Locator.DropAsync, the aria snapshot as JSON, screencasts, WebMCP, background pages and trace groups.</summary>
[TestClass]
public class SurfaceAdditionTests : BrowserTestBase
{
    private const string DropTarget = """
<div id='zone' style='width:100px;height:100px'></div>
<script>
  window.dropped = null;
  const zone = document.getElementById('zone');
  zone.addEventListener('dragover', (e) => e.preventDefault());
  zone.addEventListener('drop', async (e) => {
    const files = Array.from(e.dataTransfer.files).map((f) => f.name + ':' + f.type);
    window.dropped = { files, text: e.dataTransfer.getData('text/plain') };
  });
</script>
""";

    [TestMethod]
    public async Task DropAsync_DeliversFilesAndData()
    {
        await SetHtmlAsync(DropTarget);

        await Page.Locator("#zone").DropAsync(new DropPayload
        {
            Files = [new FilePayload("notes.txt", "text/plain", Encoding.UTF8.GetBytes("hello"))],
            Data = [new KeyValuePair<string, string>("text/plain", "dropped text")],
        });

        var files = await Page.EvaluateAsync<string[]>("window.dropped.files");
        CollectionAssert.AreEqual(new[] { "notes.txt:text/plain" }, files);
        Assert.AreEqual("dropped text", await Page.EvaluateAsync<string>("window.dropped.text"));
    }

    [TestMethod]
    public async Task DropAsync_ReadsFilePaths()
    {
        await SetHtmlAsync(DropTarget);
        var path = Path.Combine(Path.GetTempPath(), $"webwright-drop-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(path, "from disk");
        try
        {
            await Page.Locator("#zone").DropAsync(new DropPayload { FilePaths = [path] });
        }
        finally
        {
            File.Delete(path);
        }

        var files = (await Page.EvaluateAsync<string[]>("window.dropped.files"))!;
        Assert.AreEqual(1, files.Length);
        Assert.IsTrue(files[0].StartsWith("webwright-drop-", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task DropAsync_ThrowsWhenTheTargetRejects()
    {
        await SetHtmlAsync("<div id='plain' style='width:50px;height:50px'></div>");

        await Assert.ThrowsAsync<WebwrightException>(() =>
            Page.Locator("#plain").DropAsync(new DropPayload { Data = [new KeyValuePair<string, string>("text/plain", "x")] },
                new LocatorDropOptions { Timeout = 1000 }));
    }

    [TestMethod]
    public async Task AriaSnapshotJSONAsync_ReturnsTheTreeAsJson()
    {
        await SetHtmlAsync("<main><h2>Title</h2><button aria-pressed='true'>Save</button></main>");

        using var json = JsonDocument.Parse(await Page.Locator("main").AriaSnapshotJSONAsync());

        var main = json.RootElement[0];
        Assert.AreEqual("main", main.GetProperty("role").GetString());
        var children = main.GetProperty("children");
        Assert.AreEqual("heading", children[0].GetProperty("role").GetString());
        Assert.AreEqual(2, children[0].GetProperty("level").GetInt32());
        Assert.IsTrue(children[1].GetProperty("pressed").GetBoolean());
    }

    [TestMethod]
    public async Task AriaSnapshotJSONAsync_DepthLimitsTheTree()
    {
        await SetHtmlAsync("<main><section><button>Deep</button></section></main>");

        using var json = JsonDocument.Parse(await Page.AriaSnapshotJSONAsync(new PageAriaSnapshotJSONOptions { Depth = 1 }));

        Assert.IsFalse(json.RootElement[0].TryGetProperty("children", out _));
    }

    [TestMethod]
    public async Task AriaSnapshotJSONAsync_AiModeAddsReferences()
    {
        await SetHtmlAsync("<button>x</button>");

        var json = await Page.Locator("button").AriaSnapshotJSONAsync(new LocatorAriaSnapshotJSONOptions { Mode = AriaSnapshotMode.Ai });

        StringAssert.Contains(json, "\"ref\":\"e");
    }

    [TestMethod]
    public async Task Screencast_DeliversJpegFrames()
    {
        await SetHtmlAsync("<div id='box' style='width:200px;height:200px'></div><script>let n = 0; const tick = () => { document.getElementById('box').style.background = 'hsl(' + (n++ % 360) + ',80%,50%)'; requestAnimationFrame(tick); }; tick();</script>");
        var frames = new List<ScreencastFrame>();
        var gate = new object();

        await using var screencast = await Page.Screencast.StartAsync(new ScreencastStartOptions
        {
            OnFrame = frame =>
            {
                lock (gate)
                {
                    frames.Add(frame);
                }

                return Task.CompletedTask;
            },
        });
        await Eventually.UntilAsync(() => { lock (gate) { return frames.Count >= 2; } }, "two screencast frames");

        ScreencastFrame first;
        lock (gate)
        {
            first = frames[0];
        }

        Assert.IsTrue(first.Data.Length > 2 && first.Data[0] == 0xFF && first.Data[1] == 0xD8, "frames are JPEG");
        Assert.IsTrue(first.ViewportWidth > 0);
    }

    [TestMethod]
    public async Task Screencast_PathIsNotSupported()
    {
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Page.Screencast.StartAsync(new ScreencastStartOptions { Path = "video.webm", OnFrame = _ => Task.CompletedTask }));
    }

    [TestMethod]
    public async Task Screencast_OverlayIsShownUntilDisposed()
    {
        await SetHtmlAsync("<p>page</p>");

        await using (await Page.Screencast.ShowOverlayAsync("<span id='badge'>live</span>"))
        {
            Assert.IsTrue(await Page.Locator("#badge").IsVisibleAsync());
        }

        Assert.AreEqual(0, await Page.Locator("#badge").CountAsync());
    }

    [TestMethod]
    public async Task Screencast_ChapterReturnsAfterItsDuration()
    {
        await SetHtmlAsync("<p>page</p>");

        await Page.Screencast.ShowChapterAsync("Part one", new ScreencastShowChapterOptions { Description = "intro", Duration = 300 });

        Assert.AreEqual(0, await Page.Locator("text=Part one").CountAsync());
    }

    [TestMethod]
    public async Task Screencast_HideAndShowOverlays()
    {
        await SetHtmlAsync("<p>page</p>");
        await Page.Screencast.ShowOverlayAsync("<span id='tag'>x</span>");

        await Page.Screencast.HideOverlaysAsync();
        Assert.IsFalse(await Page.Locator("#tag").IsVisibleAsync());

        await Page.Screencast.ShowOverlaysAsync();
        Assert.IsTrue(await Page.Locator("#tag").IsVisibleAsync());
    }

    [TestMethod]
    public async Task ShowActions_AnnotatesTheElementsActionsTouch()
    {
        await SetHtmlAsync("<button id='go' style='width:80px;height:30px'>Go</button>");

        await using (await Page.Screencast.ShowActionsAsync(new ScreencastShowActionsOptions { Duration = 5000 }))
        {
            await Page.Locator("#go").ClickAsync();
            Assert.AreEqual(1, await Page.Locator("text=click").CountAsync(), "the click's title is drawn");
        }
    }

    [TestMethod]
    public async Task WebMcp_ToolsAreListedAndCalled()
    {
        await SetHtmlAsync("""
<script>
  navigator.modelContext = {
    tools: [],
    registerTool(tool) { this.tools.push(tool); },
  };
</script>
""");
        Assert.AreEqual(0, (await Page.Webmcp.ToolsAsync()).Count);

        await Page.EvaluateAsync(@"navigator.modelContext.registerTool({ name: 'add', description: 'adds', inputSchema: { type: 'object' },
  execute(input) { return { sum: input.a + input.b }; } })");

        var tools = await Page.Webmcp.ToolsAsync();
        Assert.AreEqual("add", tools.Single().Name);
        Assert.AreEqual("adds", tools.Single().Description);

        var sum = await Page.Webmcp.CallToolAsync<JsonElement>("add", new { a = 2, b = 3 });
        Assert.AreEqual(5, sum.GetProperty("sum").GetInt32());
    }

    [TestMethod]
    public async Task WebMcp_FailsWhenTheBrowserHasNoModelContext()
    {
        await SetHtmlAsync("<p>plain</p>");

        await Assert.ThrowsAsync<NotSupportedException>(() => Page.Webmcp.ToolsAsync());
    }

    [TestMethod]
    public void BackgroundPages_IsAlwaysEmpty()
    {
        Assert.AreEqual(0, Context.BackgroundPages.Count);
    }

    [TestMethod]
    public async Task TraceGroup_IsRecordedAroundItsActions()
    {
        await SetHtmlAsync("<button>Step</button>");
        var path = Path.Combine(Path.GetTempPath(), $"webwright-group-{Guid.NewGuid():N}.html");
        await Context.Tracing.StartAsync();
        try
        {
            await using (await Context.Tracing.GroupAsync("checkout flow"))
            {
                await Page.Locator("button").ClickAsync();
            }

            await Context.Tracing.StopAsync(path);
            var html = await File.ReadAllTextAsync(path);
            Assert.IsTrue(html.Contains("checkout flow", StringComparison.Ordinal));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task TraceGroupEnd_WithoutAGroupThrows()
    {
        await Context.Tracing.StartAsync();
        try
        {
            await Assert.ThrowsAsync<WebwrightException>(() => Context.Tracing.GroupEndAsync());
        }
        finally
        {
            await Context.Tracing.StopAsync();
        }
    }
}
