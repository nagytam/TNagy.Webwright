using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class AbstractionTests : BrowserTestBase
{
    [TestMethod]
    public async Task PageAndLocatorsWorkThroughTheirInterfaces()
    {
        IPage page = Page;
        IBrowserContext context = Context;
        IBrowser browser = Browser;

        Assert.AreSame(context, page.Context);
        Assert.AreSame(browser, context.Browser);
        Assert.IsTrue(browser.IsConnected);
        Assert.IsTrue(context.Pages.Contains(page));

        await page.SetContentAsync("<button onclick=\"window.clicked = true\">Go</button><input aria-label='Name'>");

        ILocator button = page.GetByText("Go");
        await button.ClickAsync();
        Assert.IsTrue(await page.EvaluateAsync<bool>("window.clicked"));

        ILocator name = page.GetByLabel("Name");
        await name.FillAsync("Ada");
        Assert.AreEqual("Ada", await name.InputValueAsync());
        Assert.AreEqual(1, await page.GetByLabel("Name").CountAsync());

        IFrame main = page.MainFrame;
        Assert.IsTrue(main.IsMainFrame);
        Assert.AreSame(page, main.Page);

        IKeyboard keyboard = page.Keyboard;
        IMouse mouse = page.Mouse;
        Assert.IsNotNull(keyboard);
        Assert.IsNotNull(mouse);
    }
}
