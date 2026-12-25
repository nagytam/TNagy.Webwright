using System.Text.RegularExpressions;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Members that the scenario tests do not reach: each is called once against a page that tells them apart.</summary>
[TestClass]
public class ApiSurfaceTests : BrowserTestBase
{
    private const string Fields = """
<label>Name <input value="Ada 42" placeholder="Your name" data-testid="name" title="The name"></label>
<img alt="Logo" src="data:image/gif;base64,R0lGODlhAQABAAAAACw=" width=10 height=10>
<div id="box" class="card wide"><b>bold</b></div>
<input type=checkbox id=agree>
<input type=checkbox id=stuck onclick="return false">
<button disabled>Off</button>
<select><option value=a>Apple</option><option value=b>Banana</option></select>
""";

    [TestMethod]
    public async Task Frames_FindElementsInTheSameWaysAsPages()
    {
        await SetHtmlAsync("<iframe></iframe>");
        await Page.EvaluateAsync<int>("(html => { document.querySelector('iframe').srcdoc = html; return 0; })", Fields);
        await Page.WaitForFunctionAsync("document.querySelector('iframe').contentDocument.querySelector('select') !== null");
        var frame = Page.Frames[1];

        Locator[] found =
        [
            frame.GetByText("bold", exact: true),
            frame.GetByText(new Regex("^bo")),
            frame.GetByRole("button"),
            frame.GetByLabel("Name"),
            frame.GetByLabel(new Regex("^Nam")),
            frame.GetByPlaceholder("Your name"),
            frame.GetByPlaceholder(new Regex("name$")),
            frame.GetByAltText("Logo"),
            frame.GetByAltText(new Regex("^Lo")),
            frame.GetByTestId("name"),
            frame.GetByTestId(new Regex("^na")),
            frame.GetByTitle("The name"),
            frame.GetByTitle(new Regex("^The")),
        ];

        foreach (var locator in found)
        {
            await Assertions.Expect(locator).ToHaveCountAsync(1);
        }

        await frame.FrameLocator("iframe").Locator("p").WaitForAsync(new WaitForOptions { State = WaitForState.Detached });
        await frame.WaitForLoadStateAsync();
        StringAssert.Contains(await frame.ContentAsync(), "Your name");
    }

    [TestMethod]
    public async Task Assertions_CoverEveryState()
    {
        await SetHtmlAsync(Fields);
        var name = Page.GetByTestId("name");
        var missing = Page.Locator("#missing");

        await Assertions.Expect(name).ToBeAttachedAsync();
        await Assertions.Expect(missing).Not.ToBeAttachedAsync();
        await Assertions.Expect(name).ToBeEditableAsync();
        await Assertions.Expect(Page.GetByRole("button")).Not.ToBeEditableAsync();
        await Assertions.Expect(name).ToHaveValueAsync(new Regex(@"\d+$"));
        await Assertions.Expect(Page.Locator("#box")).ToHaveClassAsync("wide");
        await Assertions.Expect(Page.Locator("#box")).Not.ToHaveClassAsync("wid");

        // Neither an assertion nor its negation holds for an element that is not there.
        foreach (var assertion in new Func<LocatorAssertions, Task>[]
        {
            e => e.Not.ToBeEnabledAsync(50),
            e => e.Not.ToBeCheckedAsync(50),
            e => e.Not.ToHaveTextAsync("x", 50),
            e => e.Not.ToContainTextAsync("x", 50),
            e => e.Not.ToHaveValueAsync("x", 50),
            e => e.Not.ToHaveValueAsync(new Regex("x"), 50),
            e => e.Not.ToHaveClassAsync("x", 50),
            e => e.Not.ToHaveAttributeAsync("x", "y", 50),
            e => e.Not.ToHaveJSPropertyAsync("x", 1, 50),
            e => e.Not.ToHaveIdAsync("x", 50),
        })
        {
            var failure = await Assert.ThrowsAsync<AssertionException>(() => assertion(Assertions.Expect(missing)));
            StringAssert.Contains(failure.Message, "element not found");
        }
    }

    [TestMethod]
    public async Task LocatorAndPageShortcuts_Work()
    {
        await SetHtmlAsync(Fields);

        Assert.AreEqual("<b>bold</b>", await Page.Locator("#box").InnerHTMLAsync());
        Assert.IsTrue(await Page.GetByRole("button").IsDisabledAsync());
        Assert.AreSame(Page.Locator("#box").Filter(new FilterOptions()).Page, Page);

        await Page.GetByTestId("name").ClearAsync();
        await Page.TypeAsync("input[data-testid=name]", "Grace");
        await Page.HoverAsync("#box");
        await Page.CheckAsync("#agree");
        await Page.CheckAsync("#agree");
        Assert.IsTrue(await Page.Locator("#agree").IsCheckedAsync());
        await Page.UncheckAsync("#agree");
        CollectionAssert.AreEqual(new[] { "b" }, (await Page.SelectOptionAsync("select", "b")).ToArray());
        await Page.SelectOptionAsync("select", ["a"], CancellationToken.None);
        await Assertions.Expect(Page.Locator("select")).ToHaveValueAsync("a");
        await Page.SelectOptionAsync("select", "b");
        await Assertions.Expect(Page.GetByTestId("name")).ToHaveValueAsync("Grace");

        var unchanged = await Assert.ThrowsAsync<WebwrightException>(() => Page.CheckAsync("#stuck"));
        StringAssert.Contains(unchanged.Message, "did not change its checked state");

        var file = Path.Combine(Path.GetTempPath(), $"webwright-box-{Guid.NewGuid():N}.png");
        try
        {
            var bytes = await Page.Locator("#box").ScreenshotAsync(new ScreenshotOptions { Path = file });
            CollectionAssert.AreEqual(bytes, await File.ReadAllBytesAsync(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [TestMethod]
    public async Task NetworkWaitsAndRoutes_AcceptPredicates()
    {
        Server.Route("/", "<title>home</title>");
        Server.Route("/data", "real");
        await Page.GotoAsync(Server.Url("/"));
        Task<string?> Fetch() => Page.EvaluateAsync<string>("fetch('/data').then(r => r.text())");

        var request = Page.WaitForRequestAsync(r => r.Url.EndsWith("/data", StringComparison.Ordinal));
        var response = Page.WaitForResponseAsync(r => r.Url.EndsWith("/data", StringComparison.Ordinal));
        await Fetch();
        await Page.RunAndWaitForRequestAsync(Fetch, r => r.Method == "GET");
        Assert.AreSame(await request, (await response).Request);

        var socket = Page.WaitForWebSocketAsync();
        await Page.EvaluateAsync<int>($"(new WebSocket('{Server.WebSocketUrl("/ws")}'), 0)");
        StringAssert.EndsWith((await socket).Url, "/ws");

        var pattern = new Regex("/data$");
        await Page.RouteAsync(pattern, route => route.FulfillAsync(new RouteFulfillOptions { Body = "faked" }));
        Assert.AreEqual("faked", await Fetch());
        await Page.UnrouteAsync(pattern);
        Assert.AreEqual("real", await Fetch());

        await Page.CloseAsync();
        await Assert.ThrowsAsync<TargetClosedException>(() => Page.RouteAsync(pattern, route => route.AbortAsync()));
    }
}
