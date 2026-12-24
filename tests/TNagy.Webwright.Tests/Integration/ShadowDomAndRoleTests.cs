using System.Text.RegularExpressions;
using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class ShadowDomTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        Server.Route("/shadow", """
<!doctype html>
<body>
<article id="card"><x-card></x-card></article>
<x-button>Slotted save</x-button>
<x-closed></x-closed>
<script>
  window.clicks = [];
  const card = document.querySelector('x-card').attachShadow({ mode: 'open' });
  card.innerHTML = `
    <style>.hint { color: red } /* stylesheet words */</style>
    <script type="text/plain">script words</scr` + `ipt>
    <div class="body"><p class="hint">Inside the shadow</p>
      <label for="n">Nickname</label><input id="n" placeholder="nick here">
      <span title="Shadow title" data-testid="shadow-id">tagged</span>
      <img alt="Shadow picture" src="data:image/gif;base64,R0lGODlhAQABAAAAACw=">
      <button onclick="window.clicks.push('inner')">Deep button</button>
      <x-nested></x-nested>
    </div>`;
  const nested = card.querySelector('x-nested').attachShadow({ mode: 'open' });
  nested.innerHTML = '<ul><li>one</li><li>two</li></ul>';
  const button = document.querySelector('x-button').attachShadow({ mode: 'open' });
  button.innerHTML = '<button><slot></slot></button>';
  button.querySelector('button').addEventListener('click', () => window.clicks.push('slotted'));
  document.querySelector('x-closed').attachShadow({ mode: 'closed' }).innerHTML = '<p>secret</p>';
</script>
""");
        await Page.GotoAsync(Server.Url("/shadow"));
    }

    [TestMethod]
    public async Task Css_PiercesOpenShadowRoots_AcrossCombinators()
    {
        await Expect(Page.Locator("p.hint")).ToHaveTextAsync("Inside the shadow");
        await Expect(Page.Locator("#card .body > p")).ToHaveCountAsync(1);
        await Expect(Page.Locator("article x-nested li:nth-child(2)")).ToHaveTextAsync("two");
        await Expect(Page.Locator("x-card > .body")).ToHaveCountAsync(1);
        await Expect(Page.Locator("label + input, x-nested li")).ToHaveCountAsync(3);
        await Expect(Page.Locator("#card > p")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#card").Locate("li")).ToHaveCountAsync(2);
        await Expect(Page.Locator("p")).ToHaveCountAsync(1);
    }

    [TestMethod]
    public async Task XPath_DoesNotPierceShadowRoots()
    {
        Assert.AreEqual(0, await Page.Locator("xpath=//p").CountAsync());
    }

    [TestMethod]
    public async Task GetByQueries_PierceShadowRoots()
    {
        Assert.AreEqual(1, await Page.GetByText("Inside the shadow").CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("button", new GetByRoleOptions { Name = "Deep button" }).CountAsync());
        Assert.AreEqual(1, await Page.GetByLabel("Nickname").CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("textbox", new GetByRoleOptions { Name = "Nickname", Exact = true }).CountAsync());
        Assert.AreEqual(1, await Page.GetByPlaceholder("nick here").CountAsync());
        Assert.AreEqual(1, await Page.GetByTitle("Shadow title").CountAsync());
        Assert.AreEqual(1, await Page.GetByTestId("shadow-id").CountAsync());
        Assert.AreEqual(1, await Page.GetByAltText("shadow picture").CountAsync());
        Assert.AreEqual(2, await Page.GetByRole("listitem").CountAsync());
        Assert.AreEqual(0, await Page.GetByText("secret").CountAsync());
    }

    [TestMethod]
    public async Task Text_IgnoresStyleAndScript()
    {
        Assert.AreEqual(0, await Page.GetByText("stylesheet words").CountAsync());
        Assert.AreEqual(0, await Page.GetByText("script words").CountAsync());
        await Expect(Page.Locator("x-card")).Not.ToContainTextAsync("words", timeout: 1_000);
        await Expect(Page.Locator("x-card")).ToContainTextAsync("Inside the shadow");
    }

    [TestMethod]
    public async Task Actions_HitTestAndFocusWorkThroughShadowRoots()
    {
        await Page.GetByRole("button", new GetByRoleOptions { Name = "Deep button" }).ClickAsync();
        await Page.GetByRole("button", new GetByRoleOptions { Name = "Slotted save" }).ClickAsync();
        // The host's text is slotted into a button inside its shadow root.
        await Page.GetByText("Slotted save").ClickAsync();
        CollectionAssert.AreEqual(new[] { "inner", "slotted", "slotted" }, await Page.EvaluateAsync<string[]>("window.clicks"));

        var input = Page.GetByLabel("Nickname");
        await input.FillAsync("Ada");
        await Expect(input).ToHaveValueAsync("Ada");
        await Expect(input).ToBeFocusedAsync();
    }

    [TestMethod]
    public async Task Click_WaitsWhileAnOverlayInAShadowRootCoversTheTarget()
    {
        await Page.EvaluateAsync<object>("""
(() => {
  const host = document.body.appendChild(document.createElement('div'));
  host.attachShadow({ mode: 'open' }).innerHTML = '<div style="position:fixed;inset:0"></div>';
})()
""");
        var error = await Assert.ThrowsAsync<WebwrightTimeoutException>(
            () => Page.GetByText("Deep button").ClickAsync(new ClickOptions { Timeout = 600 }));
        StringAssert.Contains(error.Message, "obscured");
    }
}

[TestClass]
public class RoleAndNameTests : BrowserTestBase
{
    private Task<int> CountAsync(string role, string name) =>
        Page.GetByRole(role, new GetByRoleOptions { Name = name, Exact = true }).CountAsync();

    [TestMethod]
    public async Task GetByRole_ExcludesHiddenElementsUnlessAsked()
    {
        await SetHtmlAsync("""
<button>Shown</button>
<button style="display:none">A</button>
<button style="visibility:hidden">B</button>
<div aria-hidden="true"><button>C</button></div>
<div style="display:none"><button>D</button></div>
<details><summary>More</summary><button>E</button></details>
<button style="opacity:0">Transparent</button>
<div style="visibility:hidden"><button style="visibility:visible">Revealed</button></div>
<select><option>Red</option><option>Green</option></select>
""");
        await Expect(Page.GetByRole("button")).ToHaveTextAsync(["Shown", "Transparent", "Revealed"]);
        await Expect(Page.GetByRole("button", new GetByRoleOptions { IncludeHidden = true })).ToHaveCountAsync(8);
        Assert.AreEqual(1, await Page.GetByRole("button", new GetByRoleOptions { Name = "C", Exact = true, IncludeHidden = true }).CountAsync());
        await Expect(Page.GetByRole("option")).ToHaveCountAsync(2);
    }

    [TestMethod]
    public async Task ImplicitRoles_FollowHtmlAria()
    {
        await SetHtmlAsync("""
<header>top</header><main><header>inner</header></main><footer>bottom</footer>
<section>plain</section><section aria-label="Named">x</section>
<form>anonymous</form><form aria-label="Login">x</form>
<table><thead><tr><th>Col</th></tr></thead><tbody><tr><th scope="row">Row</th><td>1</td></tr></tbody></table>
<table role="grid"><tr><td>g</td></tr></table>
<table role="presentation"><tr><td>layout</td></tr></table>
<input list="l" aria-label="pick"><datalist id="l"><option value="x"></option></datalist>
<input type="search" aria-label="find"><input type="password" aria-label="pw">
<fieldset><legend>Address</legend></fieldset>
<p>para</p><output>out</output>
<img alt="" src="x"><img alt="" title="Titled" src="x">
<button role="presentation">still a button</button>
<div role="bogus link">fallback</div>
""");
        Assert.AreEqual(1, await Page.GetByRole("banner").CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("contentinfo").CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("region").CountAsync());
        Assert.AreEqual(1, await CountAsync("form", "Login"));
        Assert.AreEqual(1, await Page.GetByRole("form").CountAsync());
        Assert.AreEqual(1, await CountAsync("columnheader", "Col"));
        Assert.AreEqual(1, await CountAsync("rowheader", "Row"));
        Assert.AreEqual(1, await Page.GetByRole("cell").CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("gridcell").CountAsync());
        Assert.AreEqual(1, await CountAsync("combobox", "pick"));
        Assert.AreEqual(1, await CountAsync("searchbox", "find"));
        Assert.AreEqual(1, await CountAsync("textbox", "pw"));
        Assert.AreEqual(1, await CountAsync("group", "Address"));
        Assert.AreEqual(1, await Page.GetByRole("paragraph").CountAsync());
        Assert.AreEqual(1, await Page.GetByRole("status").CountAsync());
        Assert.AreEqual(1, await CountAsync("img", "Titled"));
        Assert.AreEqual(1, await Page.GetByRole("img").CountAsync());
        Assert.AreEqual(1, await CountAsync("button", "still a button"));
        Assert.AreEqual(1, await CountAsync("link", "fallback"));
    }

    [TestMethod]
    public async Task AccessibleNames_FollowAccname()
    {
        await SetHtmlAsync("""
<style>.icon::before { content: "Star " } .req::after { content: " (required)" }</style>
<span id="a">Billing</span><span id="b" style="display:none">address</span>
<input aria-labelledby="a b" aria-label="ignored">
<button id="self" aria-label="Remove" aria-labelledby="self file"></button><span id="file">report.pdf</span>
<input type="checkbox" id="flash"><label for="flash">Flash <input type="number" value="3"> times</label>
<a href="#"><img alt="Home" src="x"> page</a>
<button><span class="icon"></span><span>favorite</span><span aria-hidden="true">hidden</span><span style="display:none">gone</span></button>
<h2><div>Two</div><div>blocks</div></h2>
<h3><span>in</span><span>line</span></h3>
<label class="req" for="m">Mail</label><input id="m">
<input type="submit"><input type="reset" value="Start over"><input type="image" alt="Go" src="x">
<svg width="10" height="10"><title>Chart</title></svg>
<table><caption>Totals</caption><tr><td>1</td></tr></table>
<input placeholder="Search here">
<button title="Tooltip only"></button>
<ul><li>not named by content</li></ul>
<label for="c">Colour</label><select id="c"><option>Red</option></select>
<button><style>.x{}</style><script></script>Clean</button>
""");
        Assert.AreEqual(1, await CountAsync("textbox", "Billing address"));
        Assert.AreEqual(1, await CountAsync("button", "Remove report.pdf"));
        Assert.AreEqual(1, await CountAsync("checkbox", "Flash 3 times"));
        Assert.AreEqual(1, await CountAsync("link", "Home page"));
        Assert.AreEqual(1, await CountAsync("button", "Star favorite"));
        Assert.AreEqual(1, await CountAsync("heading", "Two blocks"));
        Assert.AreEqual(1, await CountAsync("heading", "inline"));
        Assert.AreEqual(1, await CountAsync("textbox", "Mail (required)"));
        Assert.AreEqual(1, await CountAsync("button", "Submit"));
        Assert.AreEqual(1, await CountAsync("button", "Start over"));
        Assert.AreEqual(1, await CountAsync("button", "Go"));
        Assert.AreEqual(1, await CountAsync("img", "Chart"));
        Assert.AreEqual(1, await CountAsync("table", "Totals"));
        Assert.AreEqual(1, await CountAsync("textbox", "Search here"));
        Assert.AreEqual(1, await CountAsync("button", "Tooltip only"));
        Assert.AreEqual(0, await CountAsync("listitem", "not named by content"));
        Assert.AreEqual(1, await CountAsync("combobox", "Colour"));
        Assert.AreEqual(1, await CountAsync("button", "Clean"));
        Assert.AreEqual(1, await Page.GetByRole("heading", new GetByRoleOptions { NameRegex = new Regex("^two", RegexOptions.IgnoreCase) }).CountAsync());
    }

    [TestMethod]
    public async Task EnabledChecks_HonorAriaDisabled()
    {
        await SetHtmlAsync("""
<button aria-disabled="true" onclick="window.n=1">Own</button>
<div role="toolbar" aria-disabled="true"><button>Inherited</button></div>
<div aria-disabled="true"><button aria-disabled="false">Overridden</button></div>
<button disabled><span>In disabled button</span></button>
""");
        await Expect(Page.GetByText("Own")).ToBeDisabledAsync();
        await Expect(Page.GetByText("Inherited")).ToBeDisabledAsync();
        await Expect(Page.GetByText("Overridden")).ToBeEnabledAsync();
        await Expect(Page.GetByText("In disabled button")).ToBeDisabledAsync();
        Assert.IsFalse(await Page.GetByText("Own").IsEnabledAsync());
        await Assert.ThrowsAsync<WebwrightTimeoutException>(() => Page.GetByText("Own").ClickAsync(new ClickOptions { Timeout = 500 }));
        await Page.EvaluateAsync<object>("setTimeout(() => document.querySelector('button').removeAttribute('aria-disabled'), 300)");
        await Page.GetByText("Own").ClickAsync();
        Assert.AreEqual(1, await Page.EvaluateAsync<int>("window.n"));
    }
}
