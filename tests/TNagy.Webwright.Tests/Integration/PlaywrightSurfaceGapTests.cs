using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Playwright members added for the surface gaps: expect defaults, web storage items, nested frame locators,
/// frame URL waits, class assertions, context close state, navigation timeouts, dialog and console events.</summary>
[TestClass]
public class PlaywrightSurfaceGapTests : BrowserTestBase
{
    [TestMethod]
    public void SetDefaultExpectTimeout_ChangesTheDefault()
    {
        var previous = DefaultTimeout;
        try
        {
            SetDefaultExpectTimeout(1234);
            Assert.AreEqual(1234, DefaultTimeout);
        }
        finally
        {
            DefaultTimeout = previous;
        }
    }

    [TestMethod]
    public async Task WebStorage_ItemsAsync_ListsEveryEntry()
    {
        Server.Route("/storage-items", "<p>storage</p>");
        await Page.GotoAsync(Server.Url("/storage-items"));
        await Page.LocalStorage.SetItemAsync("first", "1");
        await Page.LocalStorage.SetItemAsync("second", "2");

        var items = await Page.LocalStorage.ItemsAsync();

        CollectionAssert.AreEquivalent(
            new[] { new WebStorageItem("first", "1"), new WebStorageItem("second", "2") },
            items.ToList());
    }

    [TestMethod]
    public async Task FrameLocator_FrameLocator_EntersNestedFrame()
    {
        await SetHtmlAsync(
            "<iframe id='outer' srcdoc=\"&lt;iframe id='inner' srcdoc='&lt;button&gt;Deep&lt;/button&gt;'&gt;&lt;/iframe&gt;\"></iframe>");

        var button = Page.FrameLocator("#outer").FrameLocator("#inner").Locator("button");
        await Expect(button).ToHaveTextAsync("Deep");
        await button.ClickAsync();
    }

    [TestMethod]
    public async Task Frame_WaitForUrlAsync_SeesAPushedUrl()
    {
        Server.Route("/frame-url-start", "<p>start</p>");
        await Page.GotoAsync(Server.Url("/frame-url-start"));
        await Page.EvaluateAsync<object>("setTimeout(() => history.pushState({}, '', '/frame-url-next'), 100)");

        await Page.MainFrame.WaitForUrlAsync(Server.Url("/frame-url-next"), 10_000);

        await Page.MainFrame.WaitForUrlAsync(url => url.EndsWith("/frame-url-next"), 1_000);
    }

    [TestMethod]
    public async Task Frame_WaitForUrlAsync_TimesOutOnAnotherUrl()
    {
        Server.Route("/frame-url-timeout", "<p>here</p>");
        await Page.GotoAsync(Server.Url("/frame-url-timeout"));

        await Assert.ThrowsAsync<TimeoutException>(() =>
            Page.MainFrame.WaitForUrlAsync(Server.Url("/elsewhere"), 300));
    }

    [TestMethod]
    public async Task LocatorAssertions_ToContainClassAsync_MatchesSubsetsOfClasses()
    {
        await SetHtmlAsync("<div id='x' class='a b c'></div>");
        var element = Page.Locator("#x");

        await Expect(element).ToContainClassAsync("b", 2_000);
        await Expect(element).ToContainClassAsync(new[] { "a", "c" }, 2_000);

        await Assert.ThrowsAsync<AssertionException>(() =>
            Expect(element).ToContainClassAsync(new[] { "a", "missing" }, 300));
    }

    [TestMethod]
    public async Task BrowserContext_IsClosed_BecomesTrueOnClose()
    {
        var context = await Browser.NewContextAsync();
        Assert.IsFalse(context.IsClosed);

        await context.CloseAsync();

        Assert.IsTrue(context.IsClosed);
    }

    [TestMethod]
    public void BrowserContext_SetDefaultNavigationTimeout_IsOverriddenByThePage()
    {
        Context.SetDefaultNavigationTimeout(4321);
        Assert.AreEqual(4321, Page.NavigationTimeout);

        Page.SetDefaultNavigationTimeout(999);
        Assert.AreEqual(999, Page.NavigationTimeout);
    }

    [TestMethod]
    public async Task BrowserContext_DialogClosed_ReportsTheDialog()
    {
        var closed = new TaskCompletionSource<Dialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        Context.DialogClosed += (_, dialog) => closed.TrySetResult(dialog);
        Page.Dialog += async (_, dialog) => await dialog.AcceptAsync();

        await Page.EvaluateAsync<object>("setTimeout(() => alert('closing'), 0)");
        var dialog = await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.AreSame(Page, dialog.Page);
    }

    [TestMethod]
    public async Task BrowserContext_RunAndWaitForConsoleMessage_SeesAMessageFromAnyPage()
    {
        await SetHtmlAsync("<p>console</p>");

        var message = await Context.RunAndWaitForConsoleMessageAsync(
            () => Page.EvaluateAsync<object>("console.log('from-context')"),
            m => m.Text == "from-context",
            10_000);

        Assert.AreEqual("from-context", message.Text);
        Assert.AreSame(Page, message.Page);
    }
}
