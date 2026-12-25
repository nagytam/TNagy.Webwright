using System.Diagnostics;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class PlaywrightParityTests : BrowserTestBase
{
    private const string Buttons = """
        <button data-qa="save">Save</button>
        <button>Cancel</button>
        <div class="card"><a href="#">Open</a><span>Hidden card</span></div>
        <div style="display:none"><button>Secret</button></div>
        """;

    [TestMethod]
    public async Task ChainsAndPseudoClasses_NarrowTheMatches()
    {
        await SetHtmlAsync(Buttons);

        Assert.AreEqual(1, await Page.Locator("role=button[name=\"Save\"]").CountAsync());
        Assert.AreEqual(2, await Page.Locator("role=button").CountAsync(), "the hidden button is not counted");
        Assert.AreEqual(1, await Page.Locator(".card >> role=link[name=\"Open\"]").CountAsync());
        Assert.AreEqual(1, await Page.Locator("button:has-text(\"Cancel\")").CountAsync());
        Assert.AreEqual(2, await Page.Locator("button:has-not-text(\"Cancel\")").CountAsync(), "Save and the hidden Secret do not contain Cancel");
        Assert.AreEqual(2, await Page.Locator("button:visible").CountAsync());
        Assert.AreEqual(1, await Page.Locator(".card:has-text(\"Hidden\") >> span").CountAsync());
    }

    [TestMethod]
    public async Task RoleStates_AreMatched()
    {
        await SetHtmlAsync("""
            <input type="checkbox" checked aria-label="Agree">
            <input type="checkbox" aria-label="Newsletter">
            <h2>Title</h2>
            """);

        Assert.AreEqual(1, await Page.Locator("role=checkbox[checked]").CountAsync());
        Assert.AreEqual(1, await Page.Locator("role=checkbox[checked=false]").CountAsync());
        Assert.AreEqual(1, await Page.Locator("role=heading[level=2]").CountAsync());
    }

    [TestMethod]
    public async Task FilterVisible_SelectsByVisibility()
    {
        await SetHtmlAsync(Buttons);

        Assert.AreEqual(2, await Page.GetByRole(AriaRole.Button).Filter(new() { Visible = true }).CountAsync());
        Assert.AreEqual(1, await Page.Locator("button").Filter(new() { Visible = false }).CountAsync(), "only the hidden Secret button");
        Assert.AreEqual(0, await Page.GetByRole(AriaRole.Button).Filter(new() { Visible = false }).CountAsync(), "role queries skip hidden elements");
    }

    [TestMethod]
    public async Task MalformedSelectors_AreRejected()
    {
        Assert.ThrowsExactly<ArgumentException>(() => LocatorStep.ParseChain(">> text=a"));
        Assert.ThrowsExactly<ArgumentException>(() => LocatorStep.ParseChain("role=button[bogus]"));
        Assert.ThrowsExactly<ArgumentException>(() => LocatorStep.ParseChain("button:has-text(\"open"));
        Assert.ThrowsExactly<ArgumentException>(() => LocatorStep.ParseSelector("a >> b"));
        Assert.HasCount(4, LocatorStep.ParseChain("div >> span:visible:has-text(\"x\")"));
    }

    [TestMethod]
    public async Task TestIdAttribute_CanBeChanged()
    {
        await using var playwright = await Playwright.CreateAsync();
        playwright.Selectors.SetTestIdAttribute("data-qa");
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync();
        await page.SetContentAsync(Buttons);

        Assert.AreEqual("Save", await page.GetByTestId("save").TextContentAsync());
        Assert.AreEqual(0, await page.GetByTestId("missing").CountAsync());
    }

    [TestMethod]
    public async Task SlowMo_DelaysEachLocatorAction()
    {
        await using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { SlowMo = 300 });
        var page = await browser.NewPageAsync();
        await page.SetContentAsync("<button>Go</button>");

        var watch = Stopwatch.StartNew();
        await page.GetByRole(AriaRole.Button).ClickAsync();

        Assert.IsGreaterThanOrEqualTo(300, watch.ElapsedMilliseconds);
    }

    [TestMethod]
    public async Task WaitForTimeout_AndDblClick()
    {
        await SetHtmlAsync("<div id=\"d\" ondblclick=\"window.dbl = (window.dbl || 0) + 1\">d</div>");

        var watch = Stopwatch.StartNew();
        await Page.WaitForTimeoutAsync(150);
        // Task.Delay can wake a little early relative to the stopwatch on some platforms, so allow for timer resolution.
        Assert.IsGreaterThanOrEqualTo(130, watch.ElapsedMilliseconds);

        await Page.DblClickAsync("#d");
        Assert.AreEqual(1, await Page.EvaluateAsync<int>("window.dbl"));
    }

    [TestMethod]
    public async Task RunAndWaitForNavigation_WaitsForTheMainFrame()
    {
        Server.Route("/start", "<a id=\"go\" href=\"/next\">go</a>");
        Server.Route("/next", "<title>next</title>");
        await Page.GotoAsync(Server.Url("/start"));

        await Page.RunAndWaitForNavigationAsync(() => Page.ClickAsync("#go"));

        Assert.AreEqual("next", await Page.TitleAsync());
    }

    [TestMethod]
    public async Task ContextEvents_PassTheContextAsSender()
    {
        Server.Route("/sender", "ok");
        var sender = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Context.Request += (s, _) => sender.TrySetResult(s);

        await Page.GotoAsync(Server.Url("/sender"));

        Assert.AreSame(Context, await sender.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [TestMethod]
    public async Task ConsoleMessages_CarryTheirLocationAndPage()
    {
        var message = new TaskCompletionSource<ConsoleMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Console += (_, m) => message.TrySetResult(m);

        await Page.EvaluateAsync<object>("console.log('located')");

        var logged = await message.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual("located", logged.Text);
        Assert.AreSame(Page, logged.Page);
        Assert.IsNotNull(logged.Location);
        Assert.AreNotEqual(default, logged.Timestamp);
    }

    [TestMethod]
    public void TimeoutErrors_AreSystemTimeoutExceptions()
    {
        Assert.IsInstanceOfType<TimeoutException>(new WebwrightTimeoutException("slow"));
    }
}
