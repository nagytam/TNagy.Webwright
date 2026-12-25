using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class PageFeatureParityTests : BrowserTestBase
{
    private const string Items = """
        <ul id="list"><li class="item">one</li><li class="item">two</li><li class="item">three</li></ul>
        <button id="go">Go</button>
        """;

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [TestMethod]
    public async Task PageQueries_ReturnHandlesAndEvaluate()
    {
        await SetHtmlAsync(Items);

        Assert.IsNull(await Page.QuerySelectorAsync(".missing"));
        await using (var first = await Page.QuerySelectorAsync(".item"))
        {
            Assert.IsNotNull(first);
            Assert.AreEqual("one", await first.TextContentAsync());
        }

        var all = await Page.QuerySelectorAllAsync(".item");
        Assert.HasCount(3, all);
        Assert.AreEqual("three", await all[2].TextContentAsync());
        Assert.AreEqual("LI", await Page.EvalOnSelectorAsync<string>(".item", "(el) => el.tagName"));
        Assert.AreEqual(3, await Page.EvalOnSelectorAllAsync<int>(".item", "(els, n) => els.length + n", 0));
        Assert.AreEqual("two", await Page.EvalOnSelectorAllAsync<string>(".item", "(els) => els[1].textContent"));
        await Assert.ThrowsAsync<WebwrightException>(() => Page.EvalOnSelectorAsync<string>(".missing", "(el) => el.tagName"));
    }

    [TestMethod]
    public async Task ElementHandles_QueryAndAct()
    {
        await SetHtmlAsync(Items);
        await using var list = await Page.QuerySelectorAsync("#list");
        Assert.IsNotNull(list);

        await using (var inner = await list.QuerySelectorAsync(".item"))
        {
            Assert.AreEqual("one", await inner!.TextContentAsync());
        }

        Assert.AreEqual(3, (await list.QuerySelectorAllAsync(".item")).Count);
        Assert.AreEqual(3, await list.EvalOnSelectorAllAsync<int>(".item", "(els) => els.length"));
        Assert.AreEqual("LI", await list.EvalOnSelectorAsync<string>(".item", "(el) => el.tagName"));
        Assert.IsFalse(await list.IsHiddenAsync());
        Assert.IsNotNull(await list.OwnerFrameAsync());
    }

    [TestMethod]
    public async Task Locators_DescribeWithinVisibleAndEvaluateAll()
    {
        await SetHtmlAsync(Items + "<div id=\"hidden\" style=\"display:none\"><li class=\"item\">four</li></div>");

        var items = Page.Locator(".item").Describe("list items");
        Assert.AreEqual("list items", items.Description);
        Assert.AreEqual(3, await items.Visible.CountAsync());
        Assert.AreEqual(1, await Page.Locator(".item").Within(Page.Locator("#hidden")).CountAsync());
        Assert.AreEqual(4, (await items.ElementHandlesAsync()).Count, "the hidden item counts too");
        Assert.AreEqual(4, await items.EvaluateAllAsync<int>("(els) => els.length"));
    }

    [TestMethod]
    public async Task WaitForFunction_OnALocator()
    {
        await SetHtmlAsync("<p id=\"status\">loading</p><script>setTimeout(() => document.getElementById('status').dataset.ready = '1', 200)</script>");

        await Page.Locator("#status").WaitForFunctionAsync("(el) => el.dataset.ready === '1'", timeout: 10_000);

        Assert.AreEqual("1", await Page.GetAttributeAsync("#status", "data-ready"));
    }

    [TestMethod]
    public async Task FrameShortcuts_MirrorThePageOnes()
    {
        await SetHtmlAsync("<input id=\"name\"><button id=\"go\" onclick=\"this.dataset.clicked = '1'\">Go</button>");
        var frame = Page.MainFrame;

        await frame.FillAsync("#name", "Ada");
        await frame.ClickAsync("#go");

        Assert.AreEqual("Ada", await frame.InputValueAsync("#name"));
        Assert.AreEqual("1", await frame.GetAttributeAsync("#go", "data-clicked"));
        Assert.IsTrue(await frame.IsEnabledAsync("#go"));
        Assert.AreEqual(1, (await frame.QuerySelectorAllAsync("button")).Count);
        Assert.AreEqual("Go", await frame.TextContentAsync("#go"));
    }

    [TestMethod]
    public async Task PageHistories_ConsoleErrorsAndRequests()
    {
        Server.Route("/history", "<title>history</title>");
        await Page.GotoAsync(Server.Url("/history"));
        await Page.RunAndWaitForConsoleMessageAsync(() => Page.EvaluateAsync<object>("console.log('kept')"), m => m.Text == "kept");
        await Page.EvaluateAsync<object>("setTimeout(() => { throw new Error('kept error') })");
        await Eventually.UntilAsync(
            async () => (await Page.PageErrorsAsync()).Any(e => e.Contains("kept error", StringComparison.Ordinal)),
            "the page error to be recorded");

        Assert.IsTrue((await Page.ConsoleMessagesAsync()).Any(m => m.Text == "kept"));
        Assert.IsTrue((await Page.PageErrorsAsync()).Any(e => e.Contains("kept error", StringComparison.Ordinal)));
        Assert.IsTrue((await Page.RequestsAsync()).Any(r => r.Url == Server.Url("/history")));

        await Page.ClearConsoleMessagesAsync();
        await Page.ClearPageErrorsAsync();
        Assert.AreEqual(0, (await Page.ConsoleMessagesAsync()).Count);
        Assert.AreEqual(0, (await Page.PageErrorsAsync()).Count);
    }

    [TestMethod]
    public async Task PageProperties_AndSmallCommands()
    {
        await SetHtmlAsync(Items);
        Assert.IsNull(Page.Frame("nobody"));
        Assert.IsNull(await Page.OpenerAsync());
        await Page.RequestGCAsync();
        await Page.HideHighlightAsync();
        StringAssert.Contains(await Page.AriaSnapshotAsync(), "list");

        await Page.SetViewportSizeAsync(new ViewportSize(640, 480));
        Assert.AreEqual(640, Page.ViewportSize!.Width);
    }

    [TestMethod]
    public async Task PageLoadEvents_FireForTheMainFrame()
    {
        Server.Route("/loads", "<title>loads</title>");
        var load = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var domReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Load += (_, _) => load.TrySetResult();
        Page.DOMContentLoaded += (_, _) => domReady.TrySetResult();

        await Page.GotoAsync(Server.Url("/loads"));

        await load.Task.WaitAsync(Wait);
        await domReady.Task.WaitAsync(Wait);
    }

    [TestMethod]
    public async Task ContextEvents_ForwardTheEventsOfItsPages()
    {
        Server.Route("/context-events", "<title>context</title>");
        var loaded = new TaskCompletionSource<Page>(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new TaskCompletionSource<WebError>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attached = new TaskCompletionSource<Frame>(TaskCreationOptions.RunContinuationsAsynchronously);
        var navigated = new TaskCompletionSource<Frame>(TaskCreationOptions.RunContinuationsAsynchronously);
        Context.PageLoad += (_, page) => loaded.TrySetResult(page);
        Context.WebError += (_, error) => errors.TrySetResult(error);
        Context.FrameAttached += (_, frame) => attached.TrySetResult(frame);
        Context.FrameNavigated += (_, frame) => navigated.TrySetResult(frame);

        await Page.GotoAsync(Server.Url("/context-events"));
        await Page.EvaluateAsync<object>("setTimeout(() => { throw new Error('context boom') })");
        await Page.EvaluateAsync<object>("(() => { const f = document.createElement('iframe'); document.body.appendChild(f); })()");

        Assert.AreSame(Page, await loaded.Task.WaitAsync(Wait));
        Assert.AreSame(Page, (await errors.Task.WaitAsync(Wait)).Page);
        StringAssert.Contains((await errors.Task).Error, "context boom");
        Assert.IsNotNull(await attached.Task.WaitAsync(Wait));
        Assert.IsNotNull(await navigated.Task.WaitAsync(Wait));
    }

    [TestMethod]
    public async Task ContextDialogEvent_TakesTheDialogInstead_OfDismissingIt()
    {
        var dialogs = new TaskCompletionSource<Dialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        Context.Dialog += (_, dialog) => dialogs.TrySetResult(dialog);

        await Page.EvaluateAsync<object>("setTimeout(() => alert('hello'), 0)");
        var dialog = await dialogs.Task.WaitAsync(Wait);
        Assert.AreEqual("hello", dialog.Message);
        await dialog.AcceptAsync();
    }

    [TestMethod]
    public async Task PageDialogClosedEvent_IsRaisedAfterTheDialogIsHandled()
    {
        var closed = new TaskCompletionSource<Dialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        Page.DialogClosed += (_, dialog) => closed.TrySetResult(dialog);

        await Page.EvaluateAsync<object>("setTimeout(() => alert('bye'), 0)");

        Assert.AreEqual("bye", (await closed.Task.WaitAsync(Wait)).Message);
    }

    [TestMethod]
    public async Task ContextPageCloseEvent_IsRaisedWhenAPageCloses()
    {
        var closed = new TaskCompletionSource<Page>(TaskCreationOptions.RunContinuationsAsynchronously);
        Context.PageClose += (_, page) => closed.TrySetResult(page);
        var extra = await Context.NewPageAsync();

        await extra.CloseAsync();

        Assert.AreSame(extra, await closed.Task.WaitAsync(Wait));
    }
}
