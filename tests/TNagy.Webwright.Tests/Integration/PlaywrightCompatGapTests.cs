using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Playwright-compatible surface added for the migration gaps: select by value, label or index, non-generic
/// EvaluateAsync, context-level WebSocket routes and the interface members.</summary>
[TestClass]
public class PlaywrightCompatGapTests : BrowserTestBase
{
    private const string ConnectAndReceive = """
new Promise((resolve, reject) => {
  const ws = new WebSocket('ws://mock.test/feed');
  ws.onmessage = (event) => resolve(event.data);
  ws.onerror = () => reject('error');
  setTimeout(() => reject('timeout'), 5000);
})
""";

    [TestMethod]
    public async Task SelectOptionValue_SelectsByValueLabelOrIndex()
    {
        await SetHtmlAsync("<select id='fruit'><option value='a'>Apple</option><option value='b'>Banana</option></select>");
        var select = Page.Locator("#fruit");

        CollectionAssert.AreEqual(new[] { "b" }, (await select.SelectOptionAsync(new SelectOptionValue { Index = 1 })).ToArray());
        CollectionAssert.AreEqual(new[] { "a" }, (await select.SelectOptionAsync(new SelectOptionValue { Label = "Apple" })).ToArray());
        CollectionAssert.AreEqual(new[] { "b" }, (await select.SelectOptionAsync(new SelectOptionValue { Value = "b" })).ToArray());
        CollectionAssert.AreEqual(new[] { "b" }, (await select.SelectOptionAsync((SelectOptionValue)"b")).ToArray());
    }

    [TestMethod]
    public async Task SelectOptionValue_MissingOptionFails()
    {
        await SetHtmlAsync("<select id='fruit'><option value='a'>Apple</option></select>");

        await Assert.ThrowsAsync<WebwrightException>(() =>
            Page.Locator("#fruit").SelectOptionAsync(new SelectOptionValue { Label = "Cherry" }, new ActionOptions { Timeout = 500 }));
    }

    [TestMethod]
    public async Task Locator_NonGenericEvaluateAsync_ReturnsJson()
    {
        await SetHtmlAsync("<div id='x' data-n='7'></div>");

        var value = await Page.Locator("#x").EvaluateAsync("el => Number(el.dataset.n)");

        Assert.IsNotNull(value);
        Assert.AreEqual(7, value.Value.GetInt32());
    }

    [TestMethod]
    public async Task BrowserContext_RouteWebSocketAsync_AppliesToExistingAndLaterPages()
    {
        await Context.RouteWebSocketAsync("ws://mock.test/feed", route => route.Send("tick"));
        await SetHtmlAsync("<p>existing</p>");

        var existing = await Page.EvaluateAsync<string>(ConnectAndReceive);
        Assert.AreEqual("tick", existing);

        var later = await Context.NewPageAsync();
        try
        {
            await later.SetContentAsync("<p>later</p>");
            var fromLater = await later.EvaluateAsync<string>(ConnectAndReceive);
            Assert.AreEqual("tick", fromLater);
        }
        finally
        {
            await later.CloseAsync();
        }
    }

    [TestMethod]
    public async Task InterfaceMembers_ExposeWebSocketRouteAndEvents()
    {
        IPage page = Page;
        var messages = new List<string>();
        page.Console += (_, message) => messages.Add(message.Text);
        await page.RouteWebSocketAsync("ws://mock.test/feed", route => route.Send("via interface"));
        await SetHtmlAsync("<p>interface</p>");

        var reply = await page.EvaluateAsync<string>(ConnectAndReceive);

        Assert.AreEqual("via interface", reply);
    }
}
