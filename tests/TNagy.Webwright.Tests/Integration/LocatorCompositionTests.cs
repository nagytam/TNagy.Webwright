using System.Text.RegularExpressions;
using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class LocatorCompositionTests : BrowserTestBase
{
    [TestInitialize]
    public Task Load() => SetHtmlAsync("""
<article><h2>Apple pie</h2><button class="buy">Buy</button><span>in stock</span></article>
<article><h2>Banana bread</h2><button class="buy" disabled>Buy</button><span>sold out</span></article>
<article><h2>Cherry tart</h2><a href="#">Notify me</a><span>sold out</span></article>
<img alt="Company logo" src="x"><img alt="Team photo" src="x"><input type="image" alt="Send" src="x">
""");

    [TestMethod]
    public async Task GetByAltText_MatchesSubstringExactAndRegex()
    {
        await Expect(Page.GetByAltText("logo")).ToHaveCountAsync(1);
        await Expect(Page.GetByAltText("logo", exact: true)).ToHaveCountAsync(0);
        await Expect(Page.GetByAltText(new Regex("^(Team|Send)"))).ToHaveCountAsync(2);
    }

    [TestMethod]
    public async Task AttributeAndLabelQueries_AcceptRegularExpressions()
    {
        await SetHtmlAsync("<label for='a'>First name</label><input id='a' placeholder='e.g. Ada' title='Given' data-testid='field-1'>");
        var pattern = RegexOptions.IgnoreCase;
        await Expect(Page.GetByLabel(new Regex("first", pattern))).ToHaveCountAsync(1);
        await Expect(Page.GetByPlaceholder(new Regex("ada$", pattern))).ToHaveCountAsync(1);
        await Expect(Page.GetByTitle(new Regex("^giv", pattern))).ToHaveCountAsync(1);
        await Expect(Page.GetByTestId(new Regex(@"^field-\d+$"))).ToHaveCountAsync(1);
        Assert.Throws<NotSupportedException>(() => Page.GetByText(new Regex("a b", RegexOptions.IgnorePatternWhitespace)));
    }

    [TestMethod]
    public async Task And_And_Or_CombineLocators()
    {
        await Expect(Page.Locator(".buy").And(Page.Locator(":disabled"))).ToHaveCountAsync(1);
        await Expect(Page.GetByRole("link").Or(Page.GetByRole("button"))).ToHaveTextAsync(["Buy", "Buy", "Notify me", ""]); // The last is the image button.
        await Expect(Page.GetByText("missing").Or(Page.GetByRole("link"))).ToHaveTextAsync("Notify me");
        await Expect(Page.GetByRole("link").Or(Page.Locator("a"))).ToHaveCountAsync(1);
    }

    [TestMethod]
    public async Task Filter_HasHasNotAndText()
    {
        var cards = Page.Locator("article");
        await Expect(cards.Filter(new FilterOptions { Has = Page.GetByRole("button") })).ToHaveCountAsync(2);
        await Expect(cards.Filter(new FilterOptions { HasNot = Page.GetByRole("button") }).Locate("h2")).ToHaveTextAsync("Cherry tart");
        await Expect(cards.Filter(new FilterOptions { HasNotText = "SOLD OUT" }).Locate("h2")).ToHaveTextAsync("Apple pie");
        await Expect(cards.Filter(new FilterOptions { HasTextRegex = new Regex("^Banana") }).Locate("h2")).ToHaveTextAsync("Banana bread");
        await Expect(cards.Filter(new FilterOptions { HasNotTextRegex = new Regex("sold", RegexOptions.IgnoreCase) })).ToHaveCountAsync(1);
        await Expect(cards.Filter(new FilterOptions { HasText = "sold out", Has = Page.GetByRole("button") }).Locate("h2")).ToHaveTextAsync("Banana bread");
        // The inner locator is evaluated relative to each candidate, so an outer ancestor cannot match inside it.
        await Expect(cards.Filter(new FilterOptions { Has = Page.Locator("article") })).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task RegexTextQueries_AndAllAsync()
    {
        await Expect(Page.GetByText(new Regex("banana|cherry", RegexOptions.IgnoreCase))).ToHaveCountAsync(2);
        var all = await Page.Locator("h2").AllAsync();
        Assert.AreEqual(3, all.Count);
        Assert.AreEqual("Cherry tart", await all[2].TextContentAsync());
    }

    [TestMethod]
    public async Task ToString_DescribesComposedLocators()
    {
        var locator = Page.Locator("article").Filter(new FilterOptions { Has = Page.GetByRole("button") }).Or(Page.Locator("a"));
        Assert.AreEqual("Locator(css=article >> filter(has: getByRole(\"button\")) >> or(css=a))", locator.ToString());
        var other = await Context.NewPageAsync();
        Assert.Throws<ArgumentException>(() => locator.And(other.Locator("a")));
    }
}

[TestClass]
public class AssertionAdditionTests : BrowserTestBase
{
    [TestInitialize]
    public Task Load() => SetHtmlAsync("""
<style>#title { color: rgb(255, 0, 0); --gap: 4px }</style>
<h1 id="title">Heading</h1>
<input id="name"><div id="empty">  </div>
<ul><li>Alpha one</li><li>Beta two</li><li>Gamma three</li></ul>
<div style="height:3000px"></div>
<p id="far">far away</p>
""");

    [TestMethod]
    public async Task ElementStateAssertions()
    {
        var input = Page.Locator("#name");
        await Expect(input).Not.ToBeFocusedAsync();
        await input.FocusAsync();
        await Expect(input).ToBeFocusedAsync();
        await Expect(input).ToBeEmptyAsync();
        await Expect(Page.Locator("#empty")).ToBeEmptyAsync();
        await input.FillAsync("x");
        await Expect(input).Not.ToBeEmptyAsync();
        await Expect(Page.Locator("h1")).Not.ToBeEmptyAsync();

        await Expect(Page.Locator("h1")).ToHaveIdAsync("title");
        await Expect(Page.Locator("h1")).ToHaveIdAsync(new Regex("^ti"));
        await Expect(Page.Locator("h1")).ToHaveCSSAsync("color", "rgb(255, 0, 0)");
        await Expect(Page.Locator("h1")).ToHaveCSSAsync("--gap", new Regex("4px"));
        await Expect(Page.Locator("h1")).Not.ToHaveCSSAsync("color", "rgb(0, 0, 0)");

        await Page.EvaluateAsync<object>("document.querySelector('#name').data = { a: 1, list: ['b'] }");
        await Expect(input).ToHaveJSPropertyAsync("value", "x");
        await Expect(input).ToHaveJSPropertyAsync("disabled", false);
        await Expect(input).ToHaveJSPropertyAsync("data", new { a = 1, list = new[] { "b" } });
        await Expect(input).Not.ToHaveJSPropertyAsync("nothing", null);
        var error = await Assert.ThrowsAsync<AssertionException>(() => Expect(input).ToHaveJSPropertyAsync("value", "y", timeout: 300));
        StringAssert.Contains(error.Message, "\"x\"");
    }

    [TestMethod]
    public async Task ToBeInViewport_FollowsScrolling()
    {
        var far = Page.Locator("#far");
        await Expect(Page.Locator("h1")).ToBeInViewportAsync(ratio: 1);
        await Expect(far).Not.ToBeInViewportAsync();
        await far.ScrollIntoViewIfNeededAsync();
        await Expect(far).ToBeInViewportAsync();
        await Expect(Page.Locator("h1")).Not.ToBeInViewportAsync();
    }

    [TestMethod]
    public async Task ListTextAssertions()
    {
        var items = Page.Locator("li");
        await Expect(items).ToHaveTextAsync(["Alpha one", "Beta two", "Gamma three"]);
        await Expect(items).ToHaveTextAsync([new Regex("^A"), new Regex("two$"), new Regex("mm")]);
        await Expect(items).ToContainTextAsync(["Alpha", "three"]);
        await Expect(items).ToContainTextAsync([new Regex("Beta"), new Regex("Gam")]);
        await Expect(items).Not.ToHaveTextAsync(["Alpha one", "Beta two"]);
        await Expect(items).Not.ToContainTextAsync(["three", "Alpha"]);
        await Assert.ThrowsAsync<AssertionException>(() => Expect(items).ToHaveTextAsync(["Alpha one"], timeout: 300));

        await Page.EvaluateAsync<object>("setTimeout(() => document.querySelector('ul').insertAdjacentHTML('beforeend', '<li>Delta</li>'), 300)");
        await Expect(items).ToContainTextAsync(["Gamma", "Delta"]);
    }

    [TestMethod]
    public async Task SoftAssertions_CollectFailuresAndReportThemTogether()
    {
        var soft = new SoftAssertions();
        await soft.Expect(Page.Locator("h1")).ToHaveTextAsync("Wrong", timeout: 200);
        await soft.Expect(Page.Locator("h1")).ToHaveTextAsync("Heading");
        await soft.Expect(Page).Not.ToHaveURLAsync("about:blank", timeout: 200);
        await soft.Expect(Page.Locator("h1")).Not.ToHaveIdAsync("title", timeout: 200);

        Assert.AreEqual(3, soft.Failures.Count);
        var error = Assert.Throws<AssertionException>(soft.AssertAll);
        StringAssert.Contains(error.Message, "toHaveText(\"Wrong\")");
        StringAssert.Contains(error.Message, "not.toHaveId");
        new SoftAssertions().AssertAll();
    }
}
