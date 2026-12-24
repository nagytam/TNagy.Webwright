using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class ScriptingTests : BrowserTestBase
{
    private sealed record Point(int X, int Y);

    private void Routes()
    {
        Server.Route("/s/plain", "<title>plain</title><p id=p>text</p>");
        Server.Route("/s/reads", "<script>window.atLoad = window.injected ?? 'missing'</script>");
        Server.Route("/s/framed", $"<iframe name=same src='/s/reads'></iframe><iframe name=cross src='{Server.CrossSiteUrl("/s/reads")}'></iframe>");
    }

    private async Task<Frame> FrameAsync(string name)
    {
        await Page.WaitForFunctionAsync($"document.querySelector('iframe[name={name}]') !== null");
        await WaitUntilAsync(() => Task.FromResult(Page.FrameByName(name) is not null));
        var frame = Page.FrameByName(name)!;
        await frame.WaitForFunctionAsync("location.pathname !== 'blank' && document.readyState === 'complete'");
        return frame;
    }

    internal static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!await condition())
        {
            Assert.IsTrue(DateTime.UtcNow < until, "The condition was not met in time.");
            await Task.Delay(50);
        }
    }

    [TestMethod]
    public async Task EvaluatePassesArgumentsToFunctions()
    {
        Assert.AreEqual(7, await Page.EvaluateAsync<int>("p => p.x + p.y", new Point(3, 4)));
        Assert.AreEqual(6, await Page.EvaluateAsync<int>("([a, b, c]) => a + b + c", new[] { 1, 2, 3 }));
        Assert.IsTrue(await Page.EvaluateAsync<bool>("o => o === null", (object?)null));
        Assert.IsTrue(await Page.EvaluateAsync<bool>("o => o.name === null", new { Name = (string?)null }));
        Assert.AreEqual("ab", await Page.EvaluateAsync<string>("async function (s) { return s + 'b'; }", "a"));
        Assert.AreEqual(2, await Page.EvaluateAsync<int>("() => 1 + 1"));
        Assert.AreEqual(3, await Page.EvaluateAsync<int>("1 + 2", new { ignored = true }));
        Assert.AreEqual(new Point(1, 2), await Page.EvaluateAsync<Point>("() => ({ x: 1, y: 2 })"));
        Assert.IsTrue(double.IsNaN(await Page.EvaluateAsync<double>("0 / 0")));
        Assert.AreEqual(double.PositiveInfinity, await Page.EvaluateAsync<double>("() => 1 / 0"));
        var error = await Assert.ThrowsAsync<EvaluationException>(() => Page.EvaluateAsync<int>("x => { throw new Error('bad ' + x); }", "thing"));
        StringAssert.Contains(error.Message, "bad thing");
    }

    [TestMethod]
    public async Task HandlesKeepObjectsAndCanBePassedBack()
    {
        await SetHtmlAsync("<button onclick='this.textContent = \"clicked\"'>go</button><input>");
        await using var list = await Page.EvaluateHandleAsync("() => [1, 2, 3]");
        Assert.IsNull(list.AsElement());
        await list.EvaluateAsync<object>("(l, n) => l.push(n)", 4);
        CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, await list.JsonValueAsync<int[]>());
        Assert.AreEqual(10, await Page.EvaluateAsync<int>("({ data, extra }) => data.reduce((a, b) => a + b, extra)", new { data = list, extra = 0 }));
        Assert.AreEqual(4, await (await list.GetPropertyAsync("length")).JsonValueAsync<int>());
        Assert.HasCount(4, await list.GetPropertiesAsync());

        var number = await Page.EvaluateHandleAsync("41");
        Assert.AreEqual(42, await number.EvaluateAsync<int>("n => n + 1"));
        Assert.AreEqual(41, await Page.EvaluateAsync<int>("n => n", number));

        var button = (await Page.EvaluateHandleAsync("() => document.querySelector('button')")).AsElement()!;
        await button.ClickAsync();
        Assert.AreEqual("clicked", await button.TextContentAsync());
        Assert.AreEqual("BUTTON", await Page.EvaluateAsync<string>("b => b.tagName", button));

        var input = await Page.Locator("input").ElementHandleAsync();
        await input.FillAsync("typed");
        Assert.AreEqual("typed", await input.InputValueAsync());
        Assert.AreEqual("typed!", await Page.Locator("input").EvaluateAsync<string>("(el, suffix) => el.value + suffix", "!"));
        var same = (await Page.Locator("input").EvaluateHandleAsync("el => el")).AsElement()!;
        Assert.IsTrue(await Page.EvaluateAsync<bool>("([a, b]) => a === b", new[] { same, input }));
        Assert.IsNull(await same.ContentFrameAsync());
        Assert.IsTrue((await same.ScreenshotAsync()).Length > 0);
        await Assert.ThrowsAsync<ArgumentException>(async () =>
        {
            await using var other = await Browser.NewContextAsync();
            await (await other.NewPageAsync()).EvaluateAsync<object>("x => x", same);
        });
    }

    [TestMethod]
    public async Task EvaluationWorksInFramesAndWorkers()
    {
        Routes();
        Server.Route("/s/worker.js", "self.base = 40;", "text/javascript");
        await Page.GotoAsync(Server.Url("/s/framed"));
        foreach (var name in new[] { "same", "cross" })
        {
            var frame = await FrameAsync(name);
            Assert.AreEqual("/s/reads:2", await frame.EvaluateAsync<string>("n => location.pathname + ':' + n", 2));
            var body = (await frame.EvaluateHandleAsync("document.body")).AsElement()!;
            Assert.AreEqual("BODY", await frame.EvaluateAsync<string>("b => b.tagName", body), name);
        }

        var worker = await Page.RunAndWaitForWorkerAsync(() => Page.EvaluateAsync<object>("void new Worker('/s/worker.js')"));
        await worker.WaitForFunctionAsync("self.base === 40");
        Assert.AreEqual(42, await worker.EvaluateAsync<int>("n => self.base + n", 2));
        var scope = await worker.EvaluateHandleAsync("self");
        Assert.AreEqual(40, await scope.EvaluateAsync<int>("s => s.base"));
    }

    [TestMethod]
    public async Task TagsAndElementHandlesReachCrossSiteFrames()
    {
        Routes();
        await Page.GotoAsync(Server.Url("/s/framed"));
        var frame = await FrameAsync("cross");
        await frame.AddScriptTagAsync(new ScriptTagOptions { Content = "window.added = location.hostname" });
        Assert.AreEqual("127.0.0.1", await frame.EvaluateAsync<string>("added"));
        var iframe = await Page.Locator("iframe[name=cross]").ElementHandleAsync();
        Assert.AreSame(frame, await iframe.ContentFrameAsync());
    }

    [TestMethod]
    public async Task InitScriptsRunBeforePageScriptsInEveryFrame()
    {
        Routes();
        await Context.AddInitScriptAsync("window.injected = 'context'");
        await Page.AddInitScriptAsync("window.injected += '+page'");
        await Page.GotoAsync(Server.Url("/s/framed"));
        foreach (var name in new[] { "same", "cross" })
        {
            var frame = await FrameAsync(name);
            Assert.AreEqual("context+page", await frame.EvaluateAsync<string>("atLoad"), name);
        }

        await Page.GotoAsync(Server.CrossSiteUrl("/s/reads"));
        Assert.AreEqual("context+page", await Page.EvaluateAsync<string>("atLoad"));
    }

    [TestMethod]
    public async Task InitScriptsOfTheContextReachPopups()
    {
        Routes();
        await Page.GotoAsync(Server.Url("/s/plain"));
        await Context.AddInitScriptAsync("window.injected = 'context'");
        await Page.AddInitScriptAsync("window.injected = 'page only'");
        foreach (var url in new[] { Server.Url("/s/reads"), Server.CrossSiteUrl("/s/reads") })
        {
            var popup = await Page.RunAndWaitForPopupAsync(() => Page.EvaluateAsync<object>("u => void window.open(u, '_blank', 'noopener')", url));
            await popup.WaitForFunctionAsync("window.atLoad !== undefined");
            Assert.AreEqual("context", await popup.EvaluateAsync<string>("atLoad"), url);
        }
    }

    [TestMethod]
    public async Task ExposedFunctionsAnswerFromPagesFramesAndLaterDocuments()
    {
        Routes();
        await Page.GotoAsync(Server.Url("/s/framed"));
        var cross = await FrameAsync("cross");
        await Page.ExposeFunctionAsync("add", (int a, int b) => a + b);
        await Page.ExposeFunctionAsync("greet", async (Point p) =>
        {
            await Task.Delay(20);
            return new { Text = $"at {p.X},{p.Y}" };
        });
        await Page.ExposeFunctionAsync("fail", new Func<string>(() => throw new InvalidOperationException("broken on purpose")));

        // Documents that were loaded already.
        Assert.AreEqual(5, await Page.EvaluateAsync<int>("add(2, 3)"));
        Assert.AreEqual(9, await cross.EvaluateAsync<int>("add(4, 5)"));
        Assert.AreEqual("at 1,2", await Page.EvaluateAsync<string>("greet({ x: 1, y: 2 }).then(r => r.text)"));
        StringAssert.Contains(await Page.EvaluateAsync<string>("fail().catch(e => e.message)"), "broken on purpose");

        // Later ones, and calls made by the page's own first script.
        Server.Route("/s/calls", "<script>add(20, 22).then(v => window.sum = v)</script>");
        await Page.GotoAsync(Server.CrossSiteUrl("/s/calls"));
        await Page.WaitForFunctionAsync("window.sum === 42");
        await Page.GotoAsync(Server.Url("/s/framed"));
        Assert.AreEqual(3, await (await FrameAsync("cross")).EvaluateAsync<int>("add(1, 2)"));
        Assert.AreEqual(7, await (await FrameAsync("same")).EvaluateAsync<int>("add(3, 4)"));

        await Assert.ThrowsAsync<WebwrightException>(() => Page.ExposeFunctionAsync("add", () => 0));
        await Assert.ThrowsAsync<WebwrightException>(() => Context.ExposeFunctionAsync("add", () => 0));
    }

    [TestMethod]
    public async Task BindingsOfTheContextTellWhoCalledAndWorkInPopups()
    {
        Routes();
        var callers = new List<BindingSource>();
        await Context.ExposeBindingAsync("who", (BindingSource source, string label) =>
        {
            lock (callers)
            {
                callers.Add(source);
            }

            return $"{label}@{new Uri(source.Frame.Url).Host}";
        });
        await Page.GotoAsync(Server.Url("/s/framed"));
        var cross = await FrameAsync("cross");
        Assert.AreEqual("frame@127.0.0.1", await cross.EvaluateAsync<string>("who('frame')"));
        Assert.AreSame(cross, callers[0].Frame);
        Assert.AreSame(Page, callers[0].Page);
        Assert.AreSame(Context, callers[0].Context);

        Server.Route("/s/popup-caller", "<script>who('popup').then(v => window.answer = v)</script>");
        var popup = await Page.RunAndWaitForPopupAsync(
            () => Page.EvaluateAsync<object>("u => void window.open(u, '_blank', 'noopener')", Server.CrossSiteUrl("/s/popup-caller")));
        await popup.WaitForFunctionAsync("window.answer === 'popup@127.0.0.1'");
        Assert.AreSame(popup, callers[^1].Page);
    }

    [TestMethod]
    public async Task ScriptAndStyleTagsAreAddedAndAwaited()
    {
        Routes();
        Server.Route("/s/lib.js", "window.lib = 'loaded';", "text/javascript");
        Server.Route("/s/lib.css", "p { color: rgb(0, 128, 0) }", "text/css");
        await Page.GotoAsync(Server.Url("/s/plain"));

        await Page.AddScriptTagAsync(new ScriptTagOptions { Url = Server.Url("/s/lib.js") });
        Assert.AreEqual("loaded", await Page.EvaluateAsync<string>("lib"));
        var inline = await Page.AddScriptTagAsync(new ScriptTagOptions { Content = "window.inline = 1" });
        Assert.AreEqual("window.inline = 1", await inline.TextContentAsync());
        Assert.AreEqual(1, await Page.EvaluateAsync<int>("inline"));
        await Page.AddScriptTagAsync(new ScriptTagOptions { Content = "window.mod = typeof import.meta", Type = "module" });
        await Page.WaitForFunctionAsync("window.mod === 'object'");

        await Page.AddStyleTagAsync(new StyleTagOptions { Url = Server.Url("/s/lib.css") });
        Assert.AreEqual("rgb(0, 128, 0)", await Page.EvaluateAsync<string>("getComputedStyle(document.querySelector('p')).color"));
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, "p { color: rgb(0, 0, 255) }");
            await Page.AddStyleTagAsync(new StyleTagOptions { Path = file });
            Assert.AreEqual("rgb(0, 0, 255)", await Page.EvaluateAsync<string>("getComputedStyle(document.querySelector('p')).color"));
        }
        finally
        {
            File.Delete(file);
        }

        await Assert.ThrowsAsync<EvaluationException>(() => Page.AddScriptTagAsync(new ScriptTagOptions { Url = Server.Url("/s/none.js") }));
        await Assert.ThrowsAsync<ArgumentException>(() => Page.AddStyleTagAsync(new StyleTagOptions()));
    }
}
