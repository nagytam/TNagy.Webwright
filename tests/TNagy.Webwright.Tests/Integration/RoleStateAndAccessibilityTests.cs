using System.Text.RegularExpressions;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Role state filters, accessibility assertions, aria snapshots, click delay and locator handlers.</summary>
[TestClass]
public class RoleStateAndAccessibilityTests : BrowserTestBase
{
    private const string Form = """
<label for="email">Email</label>
<input id="email" aria-describedby="hint" aria-invalid="true" aria-errormessage="err">
<span id="hint">We never share it</span>
<span id="err">Enter a valid email</span>
""";

    [TestMethod]
    public async Task GetByRole_FiltersByStates()
    {
        await SetHtmlAsync("""
<h2>Two</h2><h3>Three</h3>
<input type=checkbox checked aria-label="Agree">
<input type=checkbox aria-label="Other">
<button aria-pressed="true">Bold</button>
<button aria-pressed="false">Italic</button>
<button disabled>Off</button>
<div role="button" aria-expanded="true">Open</div>
<ul role="listbox"><li role="option" aria-selected="true">One</li><li role="option">Two</li></ul>
""");

        Assert.AreEqual(1, await Page.GetByRole("heading", new GetByRoleOptions { Level = 2 }).CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("heading", new GetByRoleOptions { Level = 3 }).CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("checkbox", new GetByRoleOptions { Checked = true }).CountAsync());
        Assert.AreEqual("Other", await Page.GetByRole("checkbox", new GetByRoleOptions { Checked = false }).AccessibleNameAsync());
        Assert.AreEqual(1, await Page.GetByRole("button", new GetByRoleOptions { Pressed = true }).CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("button", new GetByRoleOptions { Disabled = true }).CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("button", new GetByRoleOptions { Expanded = true }).CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("option", new GetByRoleOptions { Selected = true }).CountAsync());
    }

    [TestMethod]
    public async Task ToHaveRole_AndAccessibleTexts()
    {
        await SetHtmlAsync(Form);
        var email = Page.GetByLabel("Email");

        await Assertions.Expect(email).ToHaveRoleAsync("textbox");
        await Assertions.Expect(email).Not.ToHaveRoleAsync("button");
        await Assertions.Expect(email).ToHaveAccessibleNameAsync("Email");
        await Assertions.Expect(email).ToHaveAccessibleNameAsync(new Regex("^Em"));
        await Assertions.Expect(email).ToHaveAccessibleDescriptionAsync("We never share it");
        await Assertions.Expect(email).ToHaveAccessibleErrorMessageAsync("Enter a valid email");
        await Assertions.Expect(email).ToHaveAccessibleErrorMessageAsync(new Regex("valid"));
    }

    [TestMethod]
    public async Task ToHaveAccessibleName_FailsWithTheActualName()
    {
        await SetHtmlAsync(Form);
        var error = await Assert.ThrowsExactlyAsync<AssertionException>(() =>
            Assertions.Expect(Page.GetByLabel("Email")).ToHaveAccessibleNameAsync("Mail", timeout: 300));
        StringAssert.Contains(error.Message, "\"Email\"");
    }

    [TestMethod]
    public async Task AccessibleErrorMessage_IsEmptyWhenTheFieldIsValid()
    {
        await SetHtmlAsync("<label>Name <input></label>");
        await Assertions.Expect(Page.GetByLabel("Name")).ToHaveAccessibleErrorMessageAsync("");
    }

    [TestMethod]
    public async Task AriaSnapshot_IsPartialAndOrdered()
    {
        await SetHtmlAsync("""
<main><h1>Store</h1>
<ul><li>Apple</li><li><button>Buy</button></li></ul>
</main>
""");
        var main = Page.Locator("main");

        var text = await main.AriaSnapshotAsync();
        StringAssert.Contains(text, "- heading \"Store\" [level=1]");
        StringAssert.Contains(text, "- button \"Buy\"");

        // Nodes may be left out, but those listed must appear in order.
        await Assertions.Expect(main).ToMatchAriaSnapshotAsync("""
- main
  - heading "Store" [level=1]
  - list
    - listitem
      - button "Buy"
""");
        await Assertions.Expect(main).ToMatchAriaSnapshotAsync("- main\n  - list\n    - listitem\n      - button /^Bu/");
        await Assertions.Expect(main).Not.ToMatchAriaSnapshotAsync("- heading \"Other\"", timeout: 300);
        await Assertions.Expect(main).Not.ToMatchAriaSnapshotAsync("- button \"Buy\"\n  - img", timeout: 300);
    }

    [TestMethod]
    public void AriaSnapshot_RejectsMalformedTemplates()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Assertions.Expect(Page.Locator("main")).ToMatchAriaSnapshotAsync("button Save"));
        Assert.ThrowsExactly<ArgumentException>(() => Assertions.Expect(Page.Locator("main")).ToMatchAriaSnapshotAsync("- list\n   - listitem"));
    }

    [TestMethod]
    public async Task Click_WithDelay_HoldsTheButtonDown()
    {
        await SetHtmlAsync("""
<button onpointerdown="window.down = performance.now()" onclick="window.held = performance.now() - window.down">Hold</button>
""");

        await Page.Locator("button").ClickAsync(new ClickOptions { Delay = 300 });

        var held = await Page.EvaluateAsync<double>("window.held");
        Assert.IsGreaterThanOrEqualTo(250.0, held);
    }

    [TestMethod]
    public async Task LocatorHandler_ClearsAnObstructionWhileTheActionWaits()
    {
        await SetHtmlAsync("""
<button id="go" onclick="window.clicked = true" style="position:fixed;top:0;left:0">Go</button>
<div id="banner" style="position:fixed;top:0;left:0;width:100%;height:100px;background:#eee">
  <button onclick="this.parentNode.remove()">Accept</button>
</div>
""");
        var handled = 0;
        await Page.AddLocatorHandlerAsync(Page.Locator("#banner"), async banner =>
        {
            handled++;
            await banner.Locate("button").ClickAsync();
        });

        await Page.Locator("#go").ClickAsync();

        Assert.IsTrue(await Page.EvaluateAsync<bool>("window.clicked === true"));
        Assert.AreEqual(1, handled);
    }

    [TestMethod]
    public async Task LocatorHandler_IsRemovedAfterItsTimes()
    {
        await SetHtmlAsync("""
<button id="go" onclick="window.clicked = true" style="position:fixed;top:0;left:0">Go</button>
<div id="banner" style="position:fixed;top:0;left:0;width:100%;height:100px;background:#eee">
  <button onclick="this.parentNode.remove()">Accept</button>
</div>
""");
        var handled = 0;
        await Page.AddLocatorHandlerAsync(Page.Locator("#banner"), async banner =>
        {
            handled++;
            await banner.Locate("button").ClickAsync();
        }, new LocatorHandlerOptions { Times = 1 });

        await Page.Locator("#go").ClickAsync();
        Assert.AreEqual(1, handled);

        // A second banner appears, but the handler has been used up, so the click is blocked and times out.
        await Page.EvaluateAsync<int>("document.body.insertAdjacentHTML('beforeend', '<div id=banner style=\"position:fixed;top:0;left:0;width:100%;height:100px\"><button>Accept</button></div>'); 0");
        await Assert.ThrowsExactlyAsync<WebwrightTimeoutException>(() => Page.Locator("#go").ClickAsync(new ClickOptions { Timeout = 500 }));
        Assert.AreEqual(1, handled);
    }
}
