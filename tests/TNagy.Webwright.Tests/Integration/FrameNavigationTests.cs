using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Navigation, content and element access for iframes: Frame.GotoAsync, SetContentAsync, WaitForNavigationAsync
/// and FrameElementAsync.</summary>
[TestClass]
public class FrameNavigationTests : BrowserTestBase
{
    [TestMethod]
    public async Task GotoAsync_NavigatesOnlyTheFrame()
    {
        Server.Route("/frame-target", "<title>Target</title><p id='t'>loaded</p>");
        await SetHtmlAsync("<iframe name='child' srcdoc='<p>old</p>'></iframe>");
        var child = await WaitForChildAsync();

        var response = await child.GotoAsync(Server.Url("/frame-target"));

        Assert.IsNotNull(response);
        await child.WaitForLoadStateAsync();
        Assert.AreEqual("loaded", await child.Locator("#t").TextContentAsync());
        Assert.AreEqual(Server.Url("/frame-target"), child.Url);
    }

    [TestMethod]
    public async Task SetContentAsync_ReplacesOnlyTheFrameDocument()
    {
        await SetHtmlAsync("<p id='top'>top</p><iframe name='child' srcdoc='<p>old</p>'></iframe>");
        var child = await WaitForChildAsync();

        await child.SetContentAsync("<button>inside</button>");

        Assert.AreEqual("inside", await child.Locator("button").TextContentAsync());
        Assert.AreEqual("top", await Page.Locator("#top").TextContentAsync());
    }

    [TestMethod]
    public async Task WaitForNavigationAsync_ReturnsAfterTheFrameNavigates()
    {
        Server.Route("/next", "<p id='n'>next</p>");
        await SetHtmlAsync($"<iframe name='child' srcdoc='<a href=\"{Server.Url("/next")}\">go</a>'></iframe>");
        var child = await WaitForChildAsync();

        await child.RunAndWaitForNavigationAsync(() => child.Locator("a").ClickAsync(), timeout: 10_000);

        Assert.AreEqual("next", await child.Locator("#n").TextContentAsync());
    }

    [TestMethod]
    [DataRow(WaitUntilState.Commit)]
    [DataRow(WaitUntilState.DOMContentLoaded)]
    [DataRow(WaitUntilState.Load)]
    public async Task WaitForNavigationAsync_HonoursWaitUntil(WaitUntilState waitUntil)
    {
        Server.Route("/next-state", "<p id='n'>next</p>");
        await SetHtmlAsync($"<iframe name='child' srcdoc='<a href=\"{Server.Url("/next-state")}\">go</a>'></iframe>");
        var child = await WaitForChildAsync();

        await child.RunAndWaitForNavigationAsync(() => child.Locator("a").ClickAsync(), waitUntil, timeout: 10_000);

        Assert.AreEqual(Server.Url("/next-state"), child.Url);
        if (waitUntil == WaitUntilState.Load)
        {
            Assert.AreEqual("next", await child.Locator("#n").TextContentAsync());
        }
    }

    [TestMethod]
    public async Task FrameElementAsync_ReturnsTheIframeElement()
    {
        await SetHtmlAsync("<iframe name='child' id='frame-el' srcdoc='<p>x</p>'></iframe>");
        var child = await WaitForChildAsync();

        var element = await child.FrameElementAsync();

        Assert.IsNotNull(element);
        Assert.AreEqual("frame-el", await element.GetAttributeAsync("id"));
    }

    [TestMethod]
    public async Task FrameElementAsync_ThrowsForTheMainFrame()
    {
        await SetHtmlAsync("<p>top</p>");

        await Assert.ThrowsAsync<WebwrightException>(() => Page.MainFrame.FrameElementAsync());
    }

    private async Task<Frame> WaitForChildAsync()
    {
        Frame? child = null;
        for (var i = 0; i < 100 && child is null; i++)
        {
            child = Page.Frames.FirstOrDefault(f => !f.IsMainFrame);
            if (child is null)
            {
                await Task.Delay(50);
            }
        }

        return child ?? throw new InvalidOperationException("No child frame appeared.");
    }
}
