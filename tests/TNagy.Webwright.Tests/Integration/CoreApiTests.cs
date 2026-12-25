using System.Text.RegularExpressions;
using TNagy.Webwright.Ai;
using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class HeadlessModeTests : BrowserTestBase
{
    [TestMethod]
    public async Task DefaultLaunch_IsHeadless()
    {
        var agent = await Page.EvaluateAsync<string>("navigator.userAgent");
        StringAssert.Contains(agent!, "HeadlessChrome");
    }

    [TestMethod]
    public void LaunchOptions_DefaultToHeadless()
    {
        Assert.IsTrue(new BrowserTypeLaunchOptions().Headless);
    }
}

[TestClass]
public class NavigationTests : BrowserTestBase
{
    [TestInitialize]
    public void Routes()
    {
        Server.Route("/one", "<!doctype html><title>One</title><h1>First</h1>");
        Server.Route("/two", "<!doctype html><title>Two</title><h1>Second</h1>");
        Server.Route("/missing-link", "<!doctype html><title>Links</title><a href='/two'>go</a>");
    }

    [TestMethod]
    public async Task Goto_LoadsTitleAndUrl()
    {
        await Page.GotoAsync(Server.Url("/one"));
        Assert.AreEqual("One", await Page.TitleAsync());
        Assert.AreEqual(Server.Url("/one"), Page.Url);
    }

    [TestMethod]
    public async Task ReloadBackAndForward_TraverseHistory()
    {
        await Page.GotoAsync(Server.Url("/one"));
        await Page.GotoAsync(Server.Url("/two"));
        Assert.IsTrue(await Page.GoBackAsync());
        Assert.AreEqual("One", await Page.TitleAsync());
        Assert.IsTrue(await Page.GoForwardAsync());
        Assert.AreEqual("Two", await Page.TitleAsync());
        await Page.ReloadAsync();
        Assert.AreEqual("Two", await Page.TitleAsync());
    }

    [TestMethod]
    public async Task GoBack_WithoutHistory_ReturnsFalse()
    {
        await Page.SetContentAsync("<p>only</p>");
        Assert.IsFalse(await Page.GoBackAsync());
    }

    [TestMethod]
    public async Task ClickingALink_NavigatesAndWaitsForLoad()
    {
        await Page.GotoAsync(Server.Url("/missing-link"));
        await Page.Locator("a").ClickAsync();
        await Page.WaitForUrlAsync(Server.Url("/two"));
        Assert.AreEqual("Two", await Page.TitleAsync());
    }

    [TestMethod]
    public async Task Content_ReturnsSerializedDocument()
    {
        await Page.SetContentAsync("<!doctype html><p id='x'>hello</p>");
        StringAssert.Contains(await Page.ContentAsync(), "<p id=\"x\">hello</p>");
    }

    [TestMethod]
    public async Task Goto_UnreachableHost_ThrowsNavigationException()
    {
        await Assert.ThrowsAsync<NavigationException>(() => Page.GotoAsync("http://127.0.0.1:1/unreachable", new GotoOptions { Timeout = 5_000 }));
    }
}

[TestClass]
public class LocatorTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        await SetHtmlAsync("""
<!doctype html>
<h1>Welcome   back</h1>
<label for="email">Email address</label><input id="email" placeholder="you@example.com">
<button>Save</button><button>Cancel</button>
<input type="checkbox" aria-label="Remember me">
<ul><li class="item">Apple</li><li class="item">Banana</li><li class="item">Cherry</li></ul>
<div data-testid="card">Card body</div>
<img alt="Logo" src="data:image/gif;base64,R0lGODlhAQABAAAAACw=">
<a href="#x" title="Docs link">Read docs</a>
""");
    }

    [TestMethod]
    public async Task Css_FindsMatchingElements()
    {
        Assert.AreEqual(3, await Page.Locator("li.item").CountAsync());
    }

    [TestMethod]
    public async Task GetByText_NormalizesWhitespace()
    {
        Assert.AreEqual("Welcome back", System.Text.RegularExpressions.Regex.Replace((await Page.GetByText("welcome back").TextContentAsync())!, @"\s+", " ").Trim());
    }

    [TestMethod]
    public async Task GetByText_Exact_RequiresFullMatch()
    {
        Assert.AreEqual(0, await Page.GetByText("Apple", exact: false).Locate("nothing").CountAsync());
        Assert.AreEqual(1, await Page.GetByText("Apple", exact: true).CountAsync());
        Assert.AreEqual(0, await Page.GetByText("Appl", exact: true).CountAsync());
    }

    [TestMethod]
    public async Task GetByRole_MatchesImplicitAndExplicitRoles()
    {
        Assert.AreEqual(2, await Page.GetByRole("button").CountAsync());
        Assert.AreEqual("Cancel", await Page.GetByRole("button", new GetByRoleOptions { Name = "cancel" }).TextContentAsync());
        Assert.AreEqual(1, await Page.GetByRole("checkbox", new GetByRoleOptions { Name = "Remember me", Exact = true }).CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("heading").CountAsync());
    }

    [TestMethod]
    public async Task GetByLabel_FindsTheControl()
    {
        Assert.AreEqual(1, await Page.GetByLabel("Email address").CountAsync());
    }

    [TestMethod]
    public async Task GetByPlaceholder_TestId_TitleAndAltText()
    {
        Assert.AreEqual(1, await Page.GetByPlaceholder("you@example.com").CountAsync());
        Assert.AreEqual("Card body", await Page.GetByTestId("card").TextContentAsync());
        Assert.AreEqual(1, await Page.GetByTitle("Docs link").CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("img", new GetByRoleOptions { Name = "Logo" }).CountAsync());
    }

    [TestMethod]
    public async Task FirstLastNth_SelectOneOfMany()
    {
        Assert.AreEqual("Apple", await Page.Locator("li.item").First.TextContentAsync());
        Assert.AreEqual("Cherry", await Page.Locator("li.item").Last.TextContentAsync());
        Assert.AreEqual("Banana", await Page.Locator("li.item").Nth(1).TextContentAsync());
    }

    [TestMethod]
    public async Task Filter_KeepsElementsContainingText()
    {
        var item = Page.Locator("li.item").Filter(new FilterOptions { HasText = "nan" });
        Assert.AreEqual("Banana", await item.TextContentAsync());
    }

    [TestMethod]
    public async Task Xpath_AndTextSelectors_Work()
    {
        Assert.AreEqual(3, await Page.Locator("xpath=//li").CountAsync());
        Assert.AreEqual(1, await Page.Locator("text=\"Apple\"").CountAsync());
    }

    [TestMethod]
    public async Task ActionsOnManyElements_FailWithStrictModeViolation()
    {
        await Assert.ThrowsAsync<StrictModeViolationException>(() => Page.Locator("li.item").ClickAsync(new ClickOptions { Timeout = 1_000 }));
    }

    [TestMethod]
    public async Task AllTextContents_ReturnsEveryMatch()
    {
        var texts = await Page.Locator("li.item").AllTextContentsAsync();
        CollectionAssert.AreEqual(new[] { "Apple", "Banana", "Cherry" }, texts.ToList());
    }

    [TestMethod]
    public async Task ChainedLocators_ScopeToTheParent()
    {
        await SetHtmlAsync("<section id='a'><button>Go</button></section><section id='b'><button>Go</button></section>");
        Assert.AreEqual(1, await Page.Locator("#b").Locate("button").CountAsync());
    }

    [TestMethod]
    public async Task EvaluateOnElement_ReceivesTheElement()
    {
        var id = await Page.Locator("#email").EvaluateAsync<string>("el => el.id");
        Assert.AreEqual("email", id);
    }

    [TestMethod]
    public async Task BoundingBox_HasPositiveSize()
    {
        var box = await Page.Locator("button").First.BoundingBoxAsync();
        Assert.IsNotNull(box);
        Assert.IsTrue(box.Width > 0 && box.Height > 0);
    }
}

[TestClass]
public class ElementActionTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        await SetHtmlAsync("""
<!doctype html>
<input id="name">
<input id="readonly" readonly value="fixed">
<input id="agree" type="checkbox">
<select id="fruit"><option value="a">Apple</option><option value="b">Banana</option></select>
<button id="hover" onmouseover="window.hovered = true">Hover</button>
<button id="double" ondblclick="window.double = true">Double</button>
<button id="disabled" disabled>Disabled</button>
<div id="hidden" style="display:none">secret</div>
<textarea id="notes"></textarea>
""");
    }

    [TestMethod]
    public async Task Fill_SetsValueAndFiresInput()
    {
        await Page.EvaluateAsync<bool>("document.getElementById('name').addEventListener('input', () => window.inputs = (window.inputs||0)+1); true");
        await Page.Locator("#name").FillAsync("Ada");
        Assert.AreEqual("Ada", await Page.Locator("#name").InputValueAsync());
        Assert.AreEqual(1, await Page.EvaluateAsync<int>("window.inputs"));
    }

    [TestMethod]
    public async Task Fill_ReadonlyInput_TimesOutAsNotEditable()
    {
        var ex = await Assert.ThrowsAsync<WebwrightTimeoutException>(() =>
            Page.Locator("#readonly").FillAsync("x", new ActionOptions { Timeout = 500 }));
        StringAssert.Contains(ex.Message, "not editable");
    }

    [TestMethod]
    public async Task Type_TypesKeyByKey()
    {
        await Page.Locator("#notes").TypeAsync("Hi!\nBye");
        Assert.AreEqual("Hi!\nBye", await Page.Locator("#notes").InputValueAsync());
    }

    [TestMethod]
    public async Task Check_Uncheck_TogglesState()
    {
        await Page.Locator("#agree").CheckAsync();
        Assert.IsTrue(await Page.Locator("#agree").IsCheckedAsync());
        await Page.Locator("#agree").UncheckAsync();
        Assert.IsFalse(await Page.Locator("#agree").IsCheckedAsync());
    }

    [TestMethod]
    public async Task SelectOption_ByValueAndLabel()
    {
        var selected = await Page.Locator("#fruit").SelectOptionAsync(new[] { "b" });
        CollectionAssert.AreEqual(new[] { "b" }, selected.ToList());
        await Page.Locator("#fruit").SelectOptionAsync(new[] { "Apple" });
        Assert.AreEqual("a", await Page.Locator("#fruit").InputValueAsync());
    }

    [TestMethod]
    public async Task Hover_TriggersMouseOver()
    {
        await Page.Locator("#hover").HoverAsync();
        Assert.IsTrue(await Page.EvaluateAsync<bool>("window.hovered === true"));
    }

    [TestMethod]
    public async Task DblClick_FiresDoubleClickHandler()
    {
        await Page.Locator("#double").DblClickAsync();
        Assert.IsTrue(await Page.EvaluateAsync<bool>("window.double === true"));
    }

    [TestMethod]
    public async Task Clicking_DisabledButton_TimesOut()
    {
        await Assert.ThrowsAsync<WebwrightTimeoutException>(() =>
            Page.Locator("#disabled").ClickAsync(new ClickOptions { Timeout = 400 }));
    }

    [TestMethod]
    public async Task Visibility_HiddenElement()
    {
        Assert.IsFalse(await Page.Locator("#hidden").IsVisibleAsync());
        Assert.IsTrue(await Page.Locator("#hidden").IsHiddenAsync());
        Assert.IsTrue(await Page.Locator("#name").IsEditableAsync());
    }

    [TestMethod]
    public async Task WaitFor_ElementAppearingLater()
    {
        await Page.EvaluateAsync<bool>("setTimeout(() => { const p = document.createElement('p'); p.id = 'late'; p.textContent = 'later'; document.body.appendChild(p); }, 300); true");
        await Page.Locator("#late").WaitForAsync(new WaitForOptions { State = WaitForState.Visible, Timeout = 5_000 });
        Assert.AreEqual("later", await Page.Locator("#late").TextContentAsync());
    }

    [TestMethod]
    public async Task WaitForHidden_ElementRemoved()
    {
        await Page.EvaluateAsync<bool>("setTimeout(() => document.getElementById('name').remove(), 200); true");
        await Page.Locator("#name").WaitForAsync(new WaitForOptions { State = WaitForState.Detached, Timeout = 5_000 });
        Assert.AreEqual(0, await Page.Locator("#name").CountAsync());
    }
}

[TestClass]
public class KeyboardAndMouseTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        await SetHtmlAsync("""
<!doctype html>
<textarea id="t"></textarea>
<div id="pad" style="width:200px;height:200px;background:#eee">pad</div>
<script>
  window.keys = [];
  document.addEventListener('keydown', e => window.keys.push(e.key));
  document.getElementById('pad').addEventListener('mousedown', e => window.down = [e.clientX, e.clientY]);
</script>
""");
    }

    [TestMethod]
    public async Task Press_SendsKeyEvents()
    {
        await Page.Keyboard.PressAsync("A");
        await Page.Keyboard.PressAsync("Enter");
        CollectionAssert.AreEqual(new[] { "A", "Enter" }, (await Page.EvaluateAsync<List<string>>("window.keys"))!);
    }

    [TestMethod]
    public async Task Chord_ShiftA_ProducesUppercase()
    {
        await Page.Locator("#t").FocusAsync();
        await Page.Keyboard.PressAsync("Shift+a");
        Assert.AreEqual("A", await Page.Locator("#t").InputValueAsync());
    }

    [TestMethod]
    public async Task InsertText_BypassesKeyEvents()
    {
        await Page.Locator("#t").FocusAsync();
        await Page.Keyboard.InsertTextAsync("pasted");
        Assert.AreEqual("pasted", await Page.Locator("#t").InputValueAsync());
    }

    [TestMethod]
    public async Task Mouse_ClickAtCoordinates_HitsTheElement()
    {
        var box = await Page.Locator("#pad").BoundingBoxAsync();
        await Page.Mouse.ClickAsync(box!.X + 10, box.Y + 10);
        Assert.IsNotNull(await Page.EvaluateAsync<object>("window.down"));
    }

    [TestMethod]
    public async Task Mouse_Wheel_ScrollsThePage()
    {
        await SetHtmlAsync("<div style='height:4000px'></div>");
        await Page.Mouse.MoveAsync(100, 100);
        await Page.Mouse.WheelAsync(0, 300);
        await Eventually.UntilAsync(async () => await Page.EvaluateAsync<double>("window.scrollY") > 0, "the wheel to scroll the page");
    }

    [TestMethod]
    public async Task UnknownKey_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Page.Keyboard.PressAsync("NoSuchKey"));
    }
}

[TestClass]
public class AssertionTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        await SetHtmlAsync("""
<!doctype html><title>Shop</title>
<p id="msg">  Order   placed </p>
<input id="qty" value="3" data-kind="number">
<button disabled>Pay</button>
<div id="hid" style="display:none">x</div>
<ul><li>1</li><li>2</li></ul>
""");
    }

    [TestMethod]
    public async Task ToHaveText_NormalizesWhitespace()
    {
        await Expect(Page.Locator("#msg")).ToHaveTextAsync("Order placed");
    }

    [TestMethod]
    public async Task ToContainText_AcceptsRegex()
    {
        await Expect(Page.Locator("#msg")).ToContainTextAsync(new Regex("placed"));
    }

    [TestMethod]
    public async Task ToHaveValue_AndAttribute()
    {
        await Expect(Page.Locator("#qty")).ToHaveValueAsync("3");
        await Expect(Page.Locator("#qty")).ToHaveAttributeAsync("data-kind", "number");
    }

    [TestMethod]
    public async Task ToHaveCount_And_Visibility()
    {
        await Expect(Page.Locator("li")).ToHaveCountAsync(2);
        await Expect(Page.Locator("#hid")).ToBeHiddenAsync();
        await Expect(Page.Locator("#msg")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task ToBeDisabled_AndEnabledState()
    {
        await Expect(Page.Locator("button")).ToBeDisabledAsync();
        await Expect(Page.Locator("button")).Not.ToBeEnabledAsync();
    }

    [TestMethod]
    public async Task NegatedAssertion_PassesWhenConditionIsFalse()
    {
        await Expect(Page.Locator("#msg")).Not.ToHaveTextAsync("Something else");
    }

    [TestMethod]
    public async Task FailingAssertion_TimesOutWithAnAssertionException()
    {
        var ex = await Assert.ThrowsAsync<AssertionException>(() =>
            Expect(Page.Locator("#msg")).ToHaveTextAsync("Wrong", timeout: 300));
        StringAssert.Contains(ex.Message, "toHaveText");
    }

    [TestMethod]
    public async Task MissingElement_NeverSatisfiesTextAssertions()
    {
        await Assert.ThrowsAsync<AssertionException>(() =>
            Expect(Page.Locator("#nope")).ToHaveTextAsync("x", timeout: 300));
    }

    [TestMethod]
    public async Task MissingElement_IsHidden()
    {
        await Expect(Page.Locator("#nope")).ToBeHiddenAsync(timeout: 300);
    }

    [TestMethod]
    public async Task PageTitleAndUrl()
    {
        await Expect(Page).ToHaveTitleAsync("Shop");
        await Expect(Page).ToHaveTitleAsync(new Regex("^Sh"));
        await Expect(Page).ToHaveURLAsync("about:blank");
    }

    [TestMethod]
    public async Task Assertion_RetriesUntilTheDomChanges()
    {
        await Page.EvaluateAsync<bool>("setTimeout(() => document.getElementById('msg').textContent = 'done', 300); true");
        await Expect(Page.Locator("#msg")).ToHaveTextAsync("done");
    }
}

[TestClass]
[Ignore("On-device AI model tests are very time intensive; disabled for now.")]
public class ChromeBuiltInModelTests : BrowserTestBase
{
    [TestMethod]
    public async Task Availability_ReturnsAKnownState()
    {
        var model = new ChromeBuiltInModel(Page);
        var state = await model.AvailabilityAsync();
        CollectionAssert.Contains(new[] { "available", "downloadable", "downloading", "unavailable", "unsupported" }, state);
    }

    [TestMethod]
    public async Task Prompt_RepliesWhenTheModelIsAvailable()
    {
        var model = new ChromeBuiltInModel(Page);
        if (await model.AvailabilityAsync() != "available")
        {
            Assert.Inconclusive("Chrome's built-in model is not available in this browser.");
        }

        var reply = await model.PromptAsync("Reply with the single word: pong");
        Assert.IsFalse(string.IsNullOrWhiteSpace(reply));
    }
}
