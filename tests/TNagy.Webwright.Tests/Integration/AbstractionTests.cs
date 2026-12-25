using System.Text.RegularExpressions;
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

    [TestMethod]
    public async Task AssertionsAcceptTheInterfaces()
    {
        IPage page = Page;
        await page.SetContentAsync("<title>Home</title><button>Go</button>");
        ILocator button = page.GetByText("Go");

        await Assertions.Expect(page).ToHaveTitleAsync("Home");
        await Assertions.Expect(button).ToBeVisibleAsync();
        await Assertions.Expect(button).Not.ToBeDisabledAsync();

        var soft = new SoftAssertions();
        await soft.Expect(page).ToHaveTitleAsync("Other", timeout: 100);
        await soft.Expect(button).ToBeHiddenAsync(timeout: 100);
        Assert.HasCount(2, soft.Failures);
    }

    [TestMethod]
    public async Task InterfaceMembersReturnInterfacesAndAcceptThem()
    {
        IPage page = Page;
        await page.SetContentAsync("<ul><li>One</li><li>Two</li></ul><iframe title='inner'></iframe><button>Go</button>");

        ILocator items = page.Locator("li");
        ILocator one = page.GetByText(new Regex("^One$"));
        Assert.AreEqual(1, await items.And(one).CountAsync());
        Assert.AreEqual(2, await one.Or(page.GetByText("Two")).CountAsync());
        await items.First.WaitForAsync();
        Assert.AreEqual("One", await items.First.EvaluateAsync<string>("e => e.textContent"));
        CollectionAssert.AreEqual(new[] { "One", "Two" }, (await items.AllTextContentsAsync()).ToArray());

        IPage popup = await page.RunAndWaitForPopupAsync(() => page.EvaluateAsync("() => { window.open('about:blank'); }"));
        await popup.CloseAsync();
    }

    [TestMethod]
    public async Task InterfaceEventsCanBeUnsubscribed()
    {
        IPage page = Page;
        IBrowserContext context = Context;
        var frames = 0;
        var opened = new List<IPage>();
        var closed = new List<IPage>();
        EventHandler<IFrame> onFrame = (_, _) => frames++;
        EventHandler<IPage> onPage = (_, opened_page) => opened.Add(opened_page);
        EventHandler<IPage> onClose = (_, closedPage) => closed.Add(closedPage);

        page.FrameNavigated += onFrame;
        context.Page += onPage;
        await page.GotoAsync("data:text/html,one");
        var second = await context.NewPageAsync();
        second.Close += onClose;
        await second.CloseAsync();
        for (var i = 0; i < 100 && (frames == 0 || closed.Count == 0); i++)
        {
            await Task.Delay(50);
        }

        Assert.AreEqual(1, frames);
        Assert.HasCount(1, opened);
        Assert.HasCount(1, closed);
        Assert.AreSame(second, closed[0]);

        page.FrameNavigated -= onFrame;
        context.Page -= onPage;
        await page.GotoAsync("data:text/html,two");
        await (await context.NewPageAsync()).CloseAsync();
        Assert.AreEqual(1, frames);
        Assert.HasCount(1, opened);
    }
}
