using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class ClockTests : BrowserTestBase
{
    private static readonly DateTimeOffset Start = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private const string Ticker = """
        <script>
          window.loadedAt = Date.now();
          window.log = [];
          setTimeout(() => log.push('timeout'), 5000);
          window.interval = setInterval(() => log.push('tick'), 1000);
        </script>
        <input type=checkbox>
        """;

    private Task<long> NowAsync() => Page.EvaluateAsync<long>("Date.now()");

    private Task<string?> LogAsync() => Page.EvaluateAsync<string>("log.join(',')");

    private async Task LoadAsync(string url = "/k/ticker")
    {
        Server.Route("/k/ticker", Ticker);
        await Page.GotoAsync(Server.Url(url));
    }

    [TestMethod]
    public async Task PausedClockRunsTimersOnlyWhenAsked()
    {
        await Page.Clock.InstallAsync(Start);
        await LoadAsync();
        await Page.Clock.PauseAtAsync(Start.AddSeconds(30));
        Assert.AreEqual(Start.AddSeconds(30).ToUnixTimeMilliseconds(), await NowAsync());
        await Page.EvaluateAsync<object>("log.length = 0");
        await Task.Delay(1200);
        Assert.AreEqual(string.Empty, await LogAsync());
        Assert.AreEqual(Start.AddSeconds(30).ToUnixTimeMilliseconds(), await NowAsync());

        await Page.Clock.RunForAsync(TimeSpan.FromSeconds(3));
        Assert.AreEqual("tick,tick,tick", await LogAsync());
        Assert.AreEqual(Start.AddSeconds(33).ToUnixTimeMilliseconds(), await NowAsync());

        await Page.EvaluateAsync<object>("log.length = 0; setTimeout(() => log.push('later'), 60000)");
        await Page.Clock.FastForwardAsync(TimeSpan.FromMinutes(2));
        Assert.AreEqual("tick,later", await LogAsync());

        // The engine's own waiting and input do not depend on the page's timers.
        await Page.Locator("input").CheckAsync();
        await Assert.ThrowsAsync<WebwrightException>(() => Page.Clock.PauseAtAsync(Start));

        await Page.Clock.ResumeAsync();
        await Page.EvaluateAsync<object>("log.length = 0");
        await Page.WaitForFunctionAsync("log.includes('tick')", new() { Timeout = 5000 });
    }

    [TestMethod]
    public async Task InstalledClockStartsAtTheTimeAndRuns()
    {
        await Page.Clock.InstallAsync(Start);
        await LoadAsync();
        var loaded = await Page.EvaluateAsync<long>("loadedAt");
        Assert.IsTrue(loaded - Start.ToUnixTimeMilliseconds() is >= 0 and < 10_000, loaded.ToString());
        Assert.AreEqual(2030, await Page.EvaluateAsync<int>("new Date().getUTCFullYear()"));
        Assert.IsTrue(await Page.EvaluateAsync<bool>("new Date() instanceof Date && typeof Date() === 'string' && new Date(0).getTime() === 0"));
        await Page.WaitForFunctionAsync("log.includes('tick')", new() { Timeout = 5000 });
        var frames = await Page.EvaluateAsync<double>("new Promise(r => { const a = performance.now(); requestAnimationFrame(b => r(b - a)); })");
        Assert.IsTrue(frames >= 0, frames.ToString());
    }

    [TestMethod]
    public async Task FixedAndSystemTimeLeaveTimersRunning()
    {
        await LoadAsync();
        await Page.Clock.SetFixedTimeAsync(Start);
        Assert.AreEqual(Start.ToUnixTimeMilliseconds(), await NowAsync());
        await Task.Delay(1200);
        Assert.AreEqual(Start.ToUnixTimeMilliseconds(), await NowAsync());
        StringAssert.Contains(await LogAsync(), "tick");

        await Page.Clock.SetSystemTimeAsync(Start.AddDays(1));
        var now = await NowAsync();
        Assert.IsTrue(now - Start.AddDays(1).ToUnixTimeMilliseconds() is >= 0 and < 10_000, now.ToString());
        await Assert.ThrowsAsync<WebwrightException>(() => Page.Clock.RunForAsync(TimeSpan.FromSeconds(1)));
    }

    [TestMethod]
    public async Task ClockReachesFramesPopupsAndLaterDocuments()
    {
        await Context.Clock.InstallAsync(Start);
        await LoadAsync();
        await Context.Clock.PauseAtAsync(Start.AddHours(1));
        var expected = Start.AddHours(1).ToUnixTimeMilliseconds();
        Server.Route("/k/framed", $"<script>window.loadedAt = Date.now()</script><iframe src='{Server.CrossSiteUrl("/k/ticker")}'></iframe>");
        await Page.GotoAsync(Server.Url("/k/framed"));
        Assert.AreEqual(expected, await Page.EvaluateAsync<long>("loadedAt"));
        var frame = Page.Frames[1];
        await frame.WaitForFunctionAsync("window.log !== undefined");
        Assert.AreEqual(expected, await frame.EvaluateAsync<long>("loadedAt"));

        await Context.Clock.RunForAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(5, await frame.EvaluateAsync<int>("log.filter(x => x === 'tick').length"));
        Assert.AreEqual(1, await frame.EvaluateAsync<int>("log.filter(x => x === 'timeout').length"));

        expected += 5000;
        var popup = await Page.RunAndWaitForPopupAsync(
            () => Page.EvaluateAsync<object>("u => void window.open(u, '_blank', 'noopener')", Server.CrossSiteUrl("/k/ticker")));
        await popup.WaitForFunctionAsync("window.log !== undefined");
        Assert.AreEqual(expected, await popup.EvaluateAsync<long>("loadedAt"));

        await Page.GotoAsync(Server.CrossSiteUrl("/k/ticker"));
        Assert.AreEqual(expected, await Page.EvaluateAsync<long>("loadedAt"));
    }
}
