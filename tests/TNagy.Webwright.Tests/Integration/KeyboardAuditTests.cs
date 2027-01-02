using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class KeyboardAuditTests : BrowserTestBase
{
    private static AccessibilityAuditOptions KeyboardOnly => new()
    {
        Contrast = false,
        Names = false,
        Aria = false,
        Keyboard = true,
    };

    [TestMethod]
    public async Task TabOrderAndFocusIndicators_AreChecked()
    {
        await SetHtmlAsync("""
            <button id="first">First</button>
            <input id="late" tabindex="5">
            <div id="fake" role="button">Fake button</div>
            <a id="plain" href="#x" style="outline:none">Plain link</a>
            <button id="last">Last</button>
            """);

        var report = await Page.Accessibility.AuditAsync(KeyboardOnly);

        var found = report.Violations.Select(v => $"{v.Rule} {v.Selector}").ToArray();
        CollectionAssert.AreEquivalent(
            new[] { "PositiveTabIndex #late", "InteractiveNotFocusable #fake", "NoFocusIndicator #plain" },
            found,
            report.ToString());
    }

    [TestMethod]
    public async Task ElementsThatTabCannotReach_AndTraps_AreReported()
    {
        await SetHtmlAsync("""
            <button id="first">First</button>
            <input id="trap" onkeydown="if (event.key === 'Tab') event.preventDefault()">
            <button id="last">Last</button>
            """);

        var report = await Page.Accessibility.AuditAsync(KeyboardOnly);

        var found = report.Violations.Select(v => $"{v.Rule} {v.Selector}").ToArray();
        CollectionAssert.AreEquivalent(new[] { "KeyboardTrap #trap", "NotKeyboardReachable #last" }, found, report.ToString());
    }

    [TestMethod]
    public async Task CleanPage_PassesTheKeyboardAudit()
    {
        await SetHtmlAsync("<main><h1>Title</h1><button>Save</button><a href=\"#top\">Top</a></main>");

        var report = await Page.Accessibility.AuditAsync(KeyboardOnly);

        Assert.IsTrue(report.Passed, report.ToString());
    }

    [TestMethod]
    public async Task KeyboardChecks_AreOffByDefault()
    {
        await SetHtmlAsync("""<button id="trap" onkeydown="event.preventDefault()">x</button><div role="button">y</div>""");

        var report = await Page.Accessibility.AuditAsync(new AccessibilityAuditOptions { Contrast = false, Names = false, Aria = false });

        Assert.IsTrue(report.Passed, report.ToString());
    }
}

[TestClass]
public class LongTaskTests : BrowserTestBase
{
    [TestMethod]
    public async Task LongTasks_AreCountedAndTheirBlockingTimeSummed()
    {
        Server.Route("/busy", """
            <!doctype html><body><h1>Busy page</h1>
            <script>
              setTimeout(() => { const end = performance.now() + 200; while (performance.now() < end) {} }, 50);
            </script>
            """);
        await Page.WebVitals.StartAsync();
        await Page.GotoAsync(Server.Url("/busy"));
        await Page.WaitForFunctionAsync("window.__webwrightVitals().longTasks.length > 0");

        var report = await Page.WebVitals.ReadAsync();

        Assert.IsTrue(report.LongTaskCount >= 1, "a task over 50 ms should be recorded");
        Assert.IsTrue(report.LongTasks.Max(t => t.Duration) >= 150, $"the busy task took {report.LongTasks.Max(t => t.Duration)} ms");
        Assert.IsTrue(report.TotalBlockingTime >= 100, $"blocking time was {report.TotalBlockingTime} ms");
        Assert.IsTrue(new PerformanceBudget { TotalBlockingTime = 1 }.Check(report).Count == 1);
    }
}
