using TNagy.Webwright.Internal;
using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class BrowserManagementTests
{
    private static TestServer Server = null!;
    private Playwright _playwright = null!;
    private string _profile = null!;

    [ClassInitialize]
    public static void Start(TestContext _) => Server = TestServer.Start();

    [ClassCleanup]
    public static async Task Stop() => await Server.DisposeAsync();

    [TestInitialize]
    public async Task SetUp()
    {
        if (!SharedBrowser.IsAvailable)
        {
            Assert.Inconclusive("No Chrome executable found.");
        }

        _playwright = await Playwright.CreateAsync();
        _profile = Path.Combine(Path.GetTempPath(), "webwright-test-" + Guid.NewGuid().ToString("N"));
    }

    [TestCleanup]
    public async Task TearDown()
    {
        if (_playwright is not null)
        {
            await _playwright.DisposeAsync();
        }

        if (_profile is not null && Directory.Exists(_profile))
        {
            Directory.Delete(_profile, recursive: true);
        }
    }

    /// <summary>A browser that the library did not launch.</summary>
    private Task<ChromeProcess> StartForeignBrowserAsync() => ChromeProcess.StartAsync(
        ChromeExecutable.Resolve(null),
        ["--remote-debugging-port=0", $"--user-data-dir={_profile}", "--headless", "--no-first-run", "about:blank"],
        _profile,
        TimeSpan.FromSeconds(30),
        CancellationToken.None);

    [TestMethod]
    public async Task ConnectOverCdp_UsesTheOpenTabs_AndClosingLeavesTheBrowserAlone()
    {
        Server.Route("/theirs", "<title>theirs</title><button onclick=\"this.textContent='done'\">Go</button>");
        using var process = await StartForeignBrowserAsync();
        var http = $"http://127.0.0.1:{process.WebSocketUrl.Port}";

        var first = await _playwright.Chromium.ConnectOverCDPAsync(process.WebSocketUrl.ToString());
        var context = first.Contexts.Single();
        var tab = context.Pages.Single();
        await tab.GotoAsync(Server.Url("/theirs"));
        await context.AddCookiesAsync([new Cookie { Name = "c", Value = "1", Url = Server.Url("/") }]);
        var opened = await context.NewPageAsync();
        await using (var isolated = await first.NewContextAsync())
        {
            await (await isolated.NewPageAsync()).GotoAsync(Server.Url("/theirs"));
            Assert.AreEqual(0, (await isolated.CookiesAsync()).Count);
        }

        var temporary = await first.NewContextAsync();
        await temporary.NewPageAsync();
        await context.CloseAsync();
        await first.CloseAsync();
        Assert.IsFalse(first.IsConnected);
        Assert.IsTrue(tab.IsClosed, "the local object is closed");

        var second = await _playwright.Chromium.ConnectOverCDPAsync(http);
        var again = second.Contexts.Single();
        Assert.AreEqual(2, again.Pages.Count, "the tabs are still there, those of the created context are not");
        var theirs = again.Pages.Single(p => p.Url == Server.Url("/theirs"));
        Assert.AreEqual("theirs", await theirs.TitleAsync());
        await theirs.GetByRole("button").ClickAsync();
        await Expect(theirs.GetByRole("button")).ToHaveTextAsync("done");
        Assert.AreEqual("1", (await again.CookiesAsync()).Single().Value);
        var popup = await theirs.RunAndWaitForPopupAsync(() => theirs.EvaluateAsync<object>("window.open('/theirs') && null"));
        Assert.AreEqual(3, again.Pages.Count);
        await popup.CloseAsync();
        await second.CloseAsync();
        Assert.IsTrue(Directory.Exists(_profile));
    }

    [TestMethod]
    public async Task ConnectOverCdp_TabThatCannotBeSetUp_IsLeftOpen()
    {
        using var process = await StartForeignBrowserAsync();
        await using var browser = await _playwright.Chromium.ConnectOverCDPAsync(process.WebSocketUrl.ToString());
        var context = browser.Contexts.Single();

        // Chrome rejects the header, so no new tab of this context can be set up.
        await Assert.ThrowsAsync<WebwrightException>(
            () => context.SetExtraHttpHeadersAsync(new Dictionary<string, string> { ["x-bad"] = "a\nb" }));

        async Task<string[]> TabsAsync() => (await browser.Connection.SendAsync("Target.getTargets", null, null))
            .GetProperty("targetInfos").EnumerateArray()
            .Where(t => t.GetProperty("type").GetString() == "page")
            .Select(t => t.GetProperty("targetId").GetString()!).ToArray();

        // A tab the user opens: not one the library asked for.
        var theirs = (await browser.Connection.SendAsync("Target.createTarget", new { url = "about:blank" }, null))
            .GetProperty("targetId").GetString()!;
        await Task.Delay(1000);
        CollectionAssert.Contains(await TabsAsync(), theirs, "the user's tab was closed");

        // A tab of the library's own is not left behind.
        var before = (await TabsAsync()).Length;
        await Assert.ThrowsAsync<WebwrightException>(() => context.NewPageAsync());
        await Task.Delay(500);
        Assert.AreEqual(before, (await TabsAsync()).Length);
    }

    [TestMethod]
    public async Task HostExit_RemovesTheProfileAndDownloadDirectories()
    {
        var browser = await _playwright.Chromium.LaunchAsync();
        var context = await browser.NewContextAsync();
        var directories = new[] { browser.UserDataDirectory!, context.DownloadDirectory! };
        Assert.IsTrue(directories.All(Directory.Exists));

        browser.CleanUpOnHostExit();

        Assert.IsFalse(directories.Any(Directory.Exists), string.Join(", ", directories.Where(Directory.Exists)));
    }

    [TestMethod]
    public async Task ConnectOverCdp_ToNothing_Fails()
    {
        var error = await Assert.ThrowsAsync<WebwrightException>(
            () => _playwright.Chromium.ConnectOverCDPAsync("http://127.0.0.1:1", new() { Timeout = 5_000 }));

        StringAssert.Contains(error.Message, "Could not connect");
    }

    [TestMethod]
    public async Task PersistentContext_KeepsItsStorage_AndItsDirectory()
    {
        Server.Route("/persist", "<title>persist</title>");
        var options = new BrowserTypeLaunchPersistentContextOptions { Locale = "fr-FR", ViewportSize = new(640, 480) };
        var context = await _playwright.Chromium.LaunchPersistentContextAsync(_profile, options);
        var page = context.Pages.Single();
        await page.GotoAsync(Server.Url("/persist"));
        Assert.AreEqual("fr-FR", await page.EvaluateAsync<string>("navigator.language"));
        Assert.AreEqual(640, await page.EvaluateAsync<int>("innerWidth"));
        await page.EvaluateAsync<object>("localStorage.setItem('k', 'v'); document.cookie = 'p=1; max-age=3600'");
        var second = await context.NewPageAsync();
        await second.GotoAsync(Server.Url("/persist"));
        Assert.AreEqual("v", StorageState.Parse(await context.StorageStateAsync()).Origins.Single().LocalStorage.Single().Value);

        await context.CloseAsync();

        Assert.IsFalse(context.Browser.IsConnected);
        Assert.IsTrue(Directory.Exists(_profile));
        await using var reopened = await _playwright.Chromium.LaunchPersistentContextAsync(_profile);
        var back = reopened.Pages[0];
        await back.GotoAsync(Server.Url("/persist"));
        Assert.AreEqual("v", await back.LocalStorage.GetItemAsync("k"));
        Assert.AreEqual("p=1", await back.EvaluateAsync<string>("document.cookie"));
    }

    [TestMethod]
    public async Task PersistentContext_RejectsAStorageState()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _playwright.Chromium.LaunchPersistentContextAsync(_profile, new() { StorageState = new() }));
    }

    [TestMethod]
    public async Task Extensions_AreLoadedIntoThePersistentContext()
    {
        var extension = Path.Combine(_profile, "extension");
        Directory.CreateDirectory(extension);
        File.WriteAllText(Path.Combine(extension, "manifest.json"), """
            {"manifest_version": 3, "name": "probe", "version": "1.0",
             "content_scripts": [{"matches": ["<all_urls>"], "js": ["content.js"]}]}
            """);
        File.WriteAllText(Path.Combine(extension, "content.js"), "document.documentElement.dataset.extension = 'loaded';");
        File.WriteAllText(Path.Combine(extension, "page.html"), "<title>extension page</title>");
        Server.Route("/extended", "<title>extended</title>");
        var options = new BrowserTypeLaunchPersistentContextOptions();
        options.Extensions.Add(extension);

        await using var context = await _playwright.Chromium.LaunchPersistentContextAsync(Path.Combine(_profile, "data"), options);
        var page = context.Pages[0];
        await page.GotoAsync(Server.Url("/extended"));

        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-extension", "loaded");
        await page.GotoAsync($"chrome-extension://{context.ExtensionIds.Single()}/page.html");
        Assert.AreEqual("extension page", await page.TitleAsync());
    }

    [TestMethod]
    public async Task Extensions_DirectoryWithoutManifest_IsRejected()
    {
        var options = new BrowserTypeLaunchPersistentContextOptions();
        options.Extensions.Add(Path.GetTempPath());

        await Assert.ThrowsAsync<ArgumentException>(() => _playwright.Chromium.LaunchPersistentContextAsync(_profile, options));
    }
}
