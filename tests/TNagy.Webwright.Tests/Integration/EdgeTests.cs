using TNagy.Webwright.Internal;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class EdgeTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task Msedge_LaunchesAndDrivesAPage()
    {
        try
        {
            ChromeExecutable.Resolve(null, "msedge");
        }
        catch (BrowserNotFoundException ex)
        {
            Assert.Inconclusive(ex.Message);
        }

        await using var playwright = await Playwright.CreateAsync();
        // Hosted Linux runners sometimes take longer than the default 30 s to start Edge (the publish workflow failed
        // that way on an identical commit that passed in CI), so give the cold start more time.
        await using var browser = await playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Channel = "msedge", Timeout = 120_000 }, TestContext.CancellationToken);
        var page = await browser.NewPageAsync();
        await page.SetContentAsync("<button onclick=\"this.textContent='clicked'\">go</button>");
        await page.Locator("button").ClickAsync();

        await Assertions.Expect(page.Locator("button")).ToHaveTextAsync("clicked");
        StringAssert.Contains(await page.EvaluateAsync<string>("() => navigator.userAgent"), "Edg/");
    }

    [TestMethod]
    public async Task EdgeChannel_UsesTheEnvironmentOverride()
    {
        var saved = Environment.GetEnvironmentVariable(ChromeExecutable.EdgeEnvironmentVariable);
        var file = Path.GetTempFileName();
        try
        {
            Environment.SetEnvironmentVariable(ChromeExecutable.EdgeEnvironmentVariable, file);
            Assert.AreEqual(file, ChromeExecutable.Resolve(null, "msedge"));
            Assert.AreEqual(file, ChromeExecutable.Resolve(null, "msedge-beta"));

            Environment.SetEnvironmentVariable(ChromeExecutable.EdgeEnvironmentVariable, file + ".missing");
            var ex = Assert.ThrowsExactly<BrowserNotFoundException>(() => ChromeExecutable.Resolve(null, "msedge"));
            StringAssert.Contains(ex.Message, ChromeExecutable.EdgeEnvironmentVariable);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ChromeExecutable.EdgeEnvironmentVariable, saved);
            File.Delete(file);
        }

        await using var playwright = await Playwright.CreateAsync();
        await Assert.ThrowsExactlyAsync<WebwrightException>(() => playwright.Chromium.LaunchAsync(
            new BrowserTypeLaunchOptions { Channel = "netscape" }, TestContext.CancellationToken));
    }

    [TestMethod]
    public void EdgeCandidates_AreEdgeExecutables()
    {
        var candidates = ChromeExecutable.EdgeCandidatePaths("msedge").ToArray();

        Assert.IsNotEmpty(candidates);
        Assert.IsTrue(candidates.All(ChromeExecutable.IsEdge));
        Assert.IsFalse(ChromeExecutable.ChromeCandidatePaths().Any(ChromeExecutable.IsEdge));
    }

    [TestMethod]
    public void EdgeArguments_MergeDisabledFeatures()
    {
        var options = new BrowserTypeLaunchOptions { Args = { "--disable-features=Mine" } };

        var arguments = TNagy.Webwright.BrowserType.BuildArguments(options, "profile", edge: true);

        var disabled = arguments.Single(a => a.StartsWith("--disable-features=", StringComparison.Ordinal));
        StringAssert.StartsWith(disabled, "--disable-features=Mine,ms");
    }
}
