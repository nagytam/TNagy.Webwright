using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class RecorderTests : BrowserTestBase
{
    [TestInitialize]
    public void Routes()
    {
        Server.Route("/r/form", """
            <label>User <input id=user></label>
            <label>Password <input id=pass type=password></label>
            <label><input type=checkbox> Keep me</label>
            <label>Color <select><option value=r>Red</option><option value=g>Green</option></select></label>
            <button data-testid=save>Save</button>
            <ul><li id=first><button>Delete</button></li><li id=second><button>Delete</button></li></ul>
            <div class=a><span>twin</span></div><div class=a><span>twin</span></div>
            <a href="/r/next">Next page</a> <a href="/r/next" target=_blank>Popup</a>
            <iframe title=inner src="/r/inner"></iframe>
            <script>document.querySelector('[data-testid=save]').dispatchEvent(new MouseEvent('click', {bubbles: true, detail: 1}))</script>
            """);
        Server.Route("/r/next", "<p>next</p>");
        Server.Route("/r/inner", "<button>Inside</button>");
    }

    private static async Task<string> UntilAsync(CodeRecorder recorder, string expected)
    {
        await ScriptingTests.WaitUntilAsync(() => Task.FromResult(recorder.Code.Contains(expected, StringComparison.Ordinal)))
            .ConfigureAwait(false);
        return recorder.Code;
    }

    private static string[] Actions(string code) =>
        code.Split('\n').Where(l => l.StartsWith("await page", StringComparison.Ordinal) || l.StartsWith("var page", StringComparison.Ordinal)).ToArray();

    [TestMethod]
    public async Task RecorderWritesTheUsersActions()
    {
        var recorder = await Context.StartRecordingAsync();
        await Page.GotoAsync(Server.Url("/r/form"));
        await Page.Locator("#user").ClickAsync();
        await Page.Keyboard.TypeAsync("a\"b\\c");
        await Page.Locator("#pass").ClickAsync();
        await Page.Keyboard.TypeAsync("very-secret");
        await Page.GetByText("Keep me").ClickAsync();
        await Page.Locator("select").FocusAsync();
        await Page.Keyboard.PressAsync("g");
        await Page.GetByTestId("save").ClickAsync();
        await Page.Locator("#second button").ClickAsync();
        await Page.Locator(".a span").Nth(1).ClickAsync();
        await Page.Locator("#user").PressAsync("Enter");
        await Page.FrameLocator("iframe").GetByRole("button").ClickAsync();
        await UntilAsync(recorder, "Inside");
        var code = await recorder.StopAsync();

        CollectionAssert.AreEqual(
            new[]
            {
                "var page = await context.NewPageAsync();",
                $"await page.GotoAsync(\"{Server.Url("/r/form")}\");",
                "await page.GetByRole(\"textbox\", new() { Name = \"User\", Exact = true }).FillAsync(\"a\\\"b\\\\c\");",
                "await page.GetByRole(\"textbox\", new() { Name = \"Password\", Exact = true }).FillAsync(Environment.GetEnvironmentVariable(\"WEBWRIGHT_PASSWORD\") ?? \"\");",
                "await page.GetByRole(\"checkbox\", new() { Name = \"Keep me\", Exact = true }).CheckAsync();",
                "await page.GetByRole(\"combobox\", new() { Name = \"Color\", Exact = true }).SelectOptionAsync(new[] { \"g\" });",
                "await page.GetByTestId(\"save\").ClickAsync();",
                "await page.Locator(\"#second\").GetByRole(\"button\", new() { Name = \"Delete\", Exact = true }).ClickAsync();",
                "await page.GetByText(\"twin\", exact: true).Nth(1).ClickAsync();",
                "await page.GetByRole(\"textbox\", new() { Name = \"User\", Exact = true }).PressAsync(\"Enter\");",
                "await page.GetByTitle(\"inner\", exact: true).ContentFrame.GetByRole(\"button\", new() { Name = \"Inside\", Exact = true }).ClickAsync();",
            },
            Actions(code),
            code);
        Assert.IsFalse(code.Contains("very-secret", StringComparison.Ordinal));

        // Nothing more is taken down after stopping.
        await Page.GetByTestId("save").ClickAsync();
        Assert.AreEqual(code, recorder.Code);
    }

    [TestMethod]
    public async Task RecorderFollowsNavigationsAndPopups()
    {
        await Page.GotoAsync(Server.Url("/r/form"));
        var recorder = await Context.StartRecordingAsync();
        var popup = await Page.RunAndWaitForPopupAsync(() => Page.GetByText("Popup").ClickAsync());
        await popup.WaitForLoadStateAsync();
        await Page.GetByText("Next page").ClickAsync();
        await Page.WaitForUrlAsync(Server.Url("/r/next"));
        var code = await recorder.StopAsync();

        CollectionAssert.AreEqual(
            new[]
            {
                "var page = await context.NewPageAsync();",
                $"await page.GotoAsync(\"{Server.Url("/r/form")}\");",
                "var page1 = await page.RunAndWaitForPopupAsync(() => page.GetByRole(\"link\", new() { Name = \"Popup\", Exact = true }).ClickAsync());",
                "await page.GetByRole(\"link\", new() { Name = \"Next page\", Exact = true }).ClickAsync();",
            },
            Actions(code),
            code);

        // Recording can be started again.
        var again = await Context.StartRecordingAsync();
        await Assert.ThrowsExactlyAsync<WebwrightException>(() => Context.StartRecordingAsync());
        await again.StopAsync();
    }

    [TestMethod]
    public async Task RecorderWaitsForAPopupThatNavigatesNowhere()
    {
        await Page.SetContentAsync("<button onclick=\"window.open()\">Open</button><button>Other</button>");
        var recorder = await Context.StartRecordingAsync();
        await Page.RunAndWaitForPopupAsync(() => Page.GetByText("Open").ClickAsync());
        await Page.GetByText("Other").ClickAsync();
        await UntilAsync(recorder, "Other");
        var code = await recorder.StopAsync();

        StringAssert.Contains(code, "var page1 = await page.RunAndWaitForPopupAsync(() => page.GetByRole(\"button\", new() { Name = \"Open\", Exact = true }).ClickAsync());");
    }

    [TestMethod]
    public async Task HostileTextStaysInsideStringLiterals()
    {
        var recorder = await Context.StartRecordingAsync();
        await Page.GotoAsync(Server.Url("/r/next"));
        await Page.EvaluateAsync<bool>("(() => { document.body.innerHTML = '<button></button>'; document.querySelector('button').textContent = '\"); Evil(); //\\u2028x'; return true })()");
        await Page.Locator("button").ClickAsync();
        await UntilAsync(recorder, "Evil");

        // A page calling the recorder itself can add only well-formed actions.
        await Page.EvaluateAsync<bool>("(() => { window.__webwright_record({kind: 'Evil()'}); window.__webwright_record({kind: 'click', steps: '[{\"kind\":\"evil\"}]'}); window.__webwright_record(5); return true })()");
        var code = await recorder.StopAsync();
        StringAssert.Contains(code, "Name = \"\\\"); Evil(); // x\", Exact = true }).ClickAsync();");
        Assert.AreEqual(3, Actions(code).Length, code);
    }

    [TestMethod]
    public async Task SuggestedLocatorsFindTheSameElement()
    {
        await Page.GotoAsync(Server.Url("/r/form"));
        foreach (var selector in new[] { "#user", "#second button", ".a span >> 1", "[data-testid=save]", "ul", "li >> 0", "iframe" })
        {
            var parts = selector.Split(" >> ");
            var locator = Page.Locator(parts[0]);
            locator = parts.Length > 1 ? locator.Nth(int.Parse(parts[1])) : locator;
            await locator.EvaluateAsync<bool>("el => { window.wanted = el; return true }");
            var suggested = await locator.SuggestAsync();
            Assert.IsTrue(await suggested.Locator.EvaluateAsync<bool>("el => el === window.wanted"), suggested.Code);
        }

        var inner = await Page.FrameLocator("iframe").Locator("button").SuggestAsync();
        Assert.AreEqual("page.GetByTitle(\"inner\", exact: true).ContentFrame.GetByRole(\"button\", new() { Name = \"Inside\", Exact = true })", inner.Code);
        Assert.AreEqual("Inside", await inner.Locator.TextContentAsync());
    }

    [TestMethod]
    public async Task PickerReturnsTheClickedElementWithoutClickingIt()
    {
        await Page.GotoAsync(Server.Url("/r/form"));
        await Page.EvaluateAsync<bool>("(() => { window.clicks = 0; addEventListener('click', () => clicks++); return true })()");
        var recorder = await Context.StartRecordingAsync();

        var picking = Page.PickLocatorAsync(timeout: 10_000);
        await Page.WaitForFunctionAsync("window.__webwright_picking === true");
        await Page.GetByTestId("save").ClickAsync();
        var picked = await picking;
        Assert.AreEqual("page.GetByTestId(\"save\")", picked!.Code);
        Assert.AreEqual("Save", await picked.Locator.TextContentAsync());
        Assert.AreEqual(0, await Page.EvaluateAsync<int>("window.clicks"));
        Assert.AreEqual(1, Actions(await recorder.StopAsync()).Length - 1, recorder.Code);

        await Page.Locator("a").First().WaitForAsync();
        await Page.WaitForFunctionAsync("window.__webwright_picking === undefined");
        picking = Page.PickLocatorAsync(timeout: 10_000);
        await Page.WaitForFunctionAsync("window.__webwright_picking === true");
        await Page.Keyboard.PressAsync("Escape");
        Assert.IsNull(await picking);

        await Assert.ThrowsExactlyAsync<WebwrightTimeoutException>(() => Page.PickLocatorAsync(timeout: 300));
        await Page.GetByTestId("save").ClickAsync();
        Assert.AreEqual(1, await Page.EvaluateAsync<int>("window.clicks"));
    }
}
