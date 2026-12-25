using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class FrameTests : BrowserTestBase
{
    private const string Inner = """
        <title>inner</title><body style="margin:0">
        <button id="b" style="margin:30px;width:120px;height:40px" onclick="this.textContent='clicked ' + event.clientX + ',' + event.clientY">Press</button>
        <input id="name" aria-label="Name"><input type="checkbox" id="c">
        <ul><li>one</li><li>two</li></ul>
        <div style="height:1500px"></div><button id="low" onclick="this.textContent='low clicked'">Low</button>
        """;

    private const string DragDocument = """
        <body style="margin:0">
        <div id="src" draggable="true" style="width:80px;height:40px;background:red">drag</div>
        <div id="dst" style="width:150px;height:80px;background:blue;margin-top:30px">drop</div>
        <script>
          src.ondragstart = e => e.dataTransfer.setData('text', 'payload');
          dst.ondragover = e => e.preventDefault();
          dst.ondrop = e => { e.preventDefault(); dst.textContent = 'dropped ' + e.dataTransfer.getData('text'); };
        </script>
        """;

    /// <summary>A page with an iframe pushed away from the origin by margins, borders and padding.</summary>
    private async Task OpenAsync(bool crossSite, string inner = Inner)
    {
        Server.Route("/inner", inner);
        var source = crossSite ? Server.CrossSiteUrl("/inner") : Server.Url("/inner");
        Server.Route("/outer", $"""
            <body style="margin:0">
            <div style="height:100px">top</div>
            <iframe name="child" id="f" src="{source}" style="margin-left:150px;width:400px;height:300px;border:10px solid black;padding:7px"></iframe>
            <div style="height:1200px"></div>
            """);
        await Page.GotoAsync(Server.Url("/outer"));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task LocatorsAndActions_WorkInsideFrames(bool crossSite)
    {
        await OpenAsync(crossSite);
        var frame = Page.FrameLocator("#f");

        await frame.GetByRole("button", new() { Name = "Press" }).ClickAsync();
        // The coordinates the page saw are the center of the button in the frame: 30 + 60, 30 + 20.
        await Expect(frame.Locator("#b")).ToHaveTextAsync("clicked 90,50");

        await frame.GetByLabel("Name").FillAsync("Ada");
        await Expect(frame.Locator("#name")).ToHaveValueAsync("Ada");
        await frame.Locator("#name").PressAsync("End");
        await Page.Keyboard.TypeAsync(" L");
        await Expect(frame.Locator("#name")).ToHaveValueAsync("Ada L");
        await frame.Locator("#c").CheckAsync();
        await Expect(frame.Locator("#c")).ToBeCheckedAsync();
        await Expect(frame.Locator("li")).ToHaveTextAsync(new[] { "one", "two" });
        Assert.AreEqual(2, await frame.Locator("li").CountAsync());
        Assert.AreEqual(1, await frame.Locator("ul").Filter(new() { Has = frame.Locator("li") }).CountAsync());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Click_ScrollsBothDocuments_AndViewportAssertionsSeeTheTopViewport(bool crossSite)
    {
        await OpenAsync(crossSite);
        var frame = Page.FrameLocator("#f");
        await Expect(frame.Locator("#b")).ToBeInViewportAsync();

        await frame.Locator("#low").ClickAsync();
        await Expect(frame.Locator("#low")).ToHaveTextAsync("low clicked");

        await Page.EvaluateAsync<object>("window.scrollTo(0, 1000)");
        await Expect(frame.Locator("#low")).Not.ToBeInViewportAsync();
        // The iframe is now above the viewport; clicking scrolls the outer page back.
        await frame.Locator("#b").ClickAsync();
        await Expect(frame.Locator("#b")).ToContainTextAsync("clicked");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task BoundingBoxAndScreenshot_AreInPageCoordinates(bool crossSite)
    {
        await OpenAsync(crossSite);
        var button = Page.FrameLocator("#f").Locator("#b");
        var box = await button.BoundingBoxAsync();

        // margin-left 150 + border 10 + padding 7 + button margin 30.
        Assert.AreEqual(197, box!.X, 0.5);
        Assert.AreEqual(147, box.Y, 0.5);
        Assert.AreEqual(120, box.Width, 0.5);
        var png = await button.ScreenshotAsync();
        Assert.AreEqual(120, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ObscuredIframe_BlocksTheClick(bool crossSite)
    {
        await OpenAsync(crossSite);
        await Page.FrameLocator("#f").Locator("#b").WaitForAsync();
        await Page.EvaluateAsync<object>(
            "document.body.insertAdjacentHTML('beforeend', '<div id=cover style=\"position:fixed;inset:0;background:red\"></div>')");

        var error = await Assert.ThrowsExactlyAsync<WebwrightTimeoutException>(
            () => Page.FrameLocator("#f").Locator("#b").ClickAsync(new() { Timeout = 1500 }));
        StringAssert.Contains(error.Message, "obscured");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task NativeDragAndDrop_WorksInsideFrames(bool crossSite)
    {
        await OpenAsync(crossSite, DragDocument);
        var frame = Page.FrameLocator("#f");

        await frame.Locator("#src").DragToAsync(frame.Locator("#dst"));

        await Expect(frame.Locator("#dst")).ToHaveTextAsync("dropped payload");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task FrameModel_ExposesNameUrlAndEvaluation(bool crossSite)
    {
        await OpenAsync(crossSite);
        await Page.FrameLocator("#f").Locator("#b").WaitForAsync();

        Assert.AreEqual(2, Page.Frames.Count);
        var frame = Page.FrameByName("child")!;
        Assert.AreEqual(crossSite, frame.Session != Page.Session, "A cross-site frame has its own protocol session.");
        Assert.AreSame(Page.MainFrame, frame.ParentFrame);
        Assert.AreSame(frame, Page.MainFrame.ChildFrames.Single());
        Assert.AreSame(frame, Page.FrameByUrl(url => url.EndsWith("/inner", StringComparison.Ordinal)));
        Assert.AreEqual("inner", await frame.TitleAsync());
        Assert.AreEqual(crossSite ? "127.0.0.1" : "localhost", await frame.EvaluateAsync<string>("location.hostname"));
        await frame.GetByText("Press").ClickAsync();
        await Expect(frame.Locator("#b")).ToContainTextAsync("clicked");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Frames_ReportEventsDialogsConsoleAndAccessibility(bool crossSite)
    {
        var attached = new TaskCompletionSource<Frame>();
        var navigated = new TaskCompletionSource<string>();
        var log = new TaskCompletionSource<string>();
        var dialog = new TaskCompletionSource<string>();
        Page.FrameAttached += (_, f) => attached.TrySetResult(f);
        Page.FrameNavigated += (_, f) =>
        {
            if (f.Url.EndsWith("/inner", StringComparison.Ordinal))
            {
                navigated.TrySetResult(f.Url);
            }
        };
        Page.Console += (_, m) => log.TrySetResult(m.Text);
        Page.Dialog += async (_, d) =>
        {
            dialog.TrySetResult(d.Message);
            await d.AcceptAsync();
        };
        await OpenAsync(crossSite, "<button onclick=\"console.log('pressed'); alert('from frame'); this.textContent='after'\">Ask</button>");
        var button = Page.FrameLocator("#f").Locator("button");

        Assert.AreEqual("button", await button.AccessibleRoleAsync());
        await button.ClickAsync();

        Assert.AreEqual("pressed", await log.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.AreEqual("from frame", await dialog.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        await Expect(button).ToHaveTextAsync("after");
        Assert.AreSame(await attached.Task.WaitAsync(TimeSpan.FromSeconds(10)), Page.Frames[1]);
        await navigated.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (crossSite)
        {
            await Assert.ThrowsExactlyAsync<NotSupportedException>(() => Page.Css.ComputedStyleAsync(button));
        }
    }

    [TestMethod]
    public async Task Frame_FollowsNavigationsBetweenSites_AndRemoval()
    {
        Server.Route("/a", "<p>first</p>");
        Server.Route("/b", "<p>second</p>");
        Server.Route("/host", $"<iframe id=f src=\"{Server.Url("/a")}\"></iframe>");
        var detached = new TaskCompletionSource<Frame>();
        Page.FrameDetached += (_, frame) => detached.TrySetResult(frame);
        await Page.GotoAsync(Server.Url("/host"));
        var paragraph = Page.FrameLocator("#f").Locator("p");
        await Expect(paragraph).ToHaveTextAsync("first");
        var child = Page.Frames[1];

        // To another site (its own process) and back.
        await Page.EvaluateAsync<object>($"f.src = '{Server.CrossSiteUrl("/b")}'");
        await Expect(paragraph).ToHaveTextAsync("second");
        Assert.AreSame(child, Page.Frames[1]);
        Assert.AreEqual(Server.CrossSiteUrl("/b"), child.Url);
        await Page.EvaluateAsync<object>($"f.src = '{Server.Url("/a")}'");
        await Expect(paragraph).ToHaveTextAsync("first");
        Assert.AreEqual("localhost", await child.EvaluateAsync<string>("location.hostname"));

        await Page.EvaluateAsync<object>("f.remove()");
        Assert.AreSame(child, await detached.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.IsTrue(child.IsDetached);
        Assert.AreEqual(1, Page.Frames.Count);
        Assert.AreEqual(0, await paragraph.CountAsync());
    }

    [TestMethod]
    public async Task NestedFrames_AcrossSites_TranslateCoordinates()
    {
        Server.Route("/leaf", "<body style=\"margin:0\"><button style=\"margin:11px\" onclick=\"this.textContent='hit'\">go</button>");
        Server.Route("/middle", $"<body style=\"margin:0\"><div style=\"height:40px\"></div><iframe id=leaf style=\"margin-left:25px\" src=\"{Server.Url("/leaf")}\"></iframe>");
        Server.Route("/top", $"<body style=\"margin:0\"><div style=\"height:60px\"></div><iframe id=middle style=\"margin-left:70px;width:500px;height:300px\" src=\"{Server.CrossSiteUrl("/middle")}\"></iframe>");
        await Page.GotoAsync(Server.Url("/top"));
        var button = Page.FrameLocator("#middle").ChildFrameLocator("#leaf").Locator("button");

        await button.ClickAsync();

        await Expect(button).ToHaveTextAsync("hit");
        var box = await button.BoundingBoxAsync();
        Assert.AreEqual(70 + 2 + 25 + 2 + 11, box!.X, 0.5);
        Assert.AreEqual(60 + 2 + 40 + 2 + 11, box.Y, 0.5);
        Assert.AreEqual(3, Page.Frames.Count);
        Assert.AreEqual(2, Page.Frames.Count(f => !f.IsMainFrame));
    }

    [TestMethod]
    public async Task ContentFrame_RejectsElementsThatAreNotFrames_AndInnerLocatorsFromOtherFrames()
    {
        await SetHtmlAsync("<div id=d></div><iframe id=f srcdoc=\"<p>hi</p>\"></iframe>");
        var error = await Assert.ThrowsExactlyAsync<WebwrightException>(() => Page.Locator("#d").ContentFrame.Locator("p").CountAsync());
        StringAssert.Contains(error.Message, "not an iframe");

        var frame = Page.Locator("#f").ContentFrame;
        await Expect(frame.GetByText("hi")).ToBeVisibleAsync();
        Assert.ThrowsExactly<ArgumentException>(() => frame.Locator("p").And(Page.Locator("p")));
        Assert.ThrowsExactly<ArgumentException>(() => Page.Locator("p").Filter(new() { Has = frame.Locator("p") }));
        Assert.AreEqual(0, await Page.FrameLocator("#missing").Locator("p").CountAsync());
    }
}
