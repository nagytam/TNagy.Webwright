using System.Text.RegularExpressions;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class BrokenResourceAndBudgetTests : BrowserTestBase
{
    [TestMethod]
    public async Task MissingImage_IsReportedAsBroken_AndIgnoredPatternsAreLeftOut()
    {
        Server.Route("/broken", """
            <!doctype html><body>
            <img src="/missing.png" alt="gone">
            <img src="/known-missing.png" alt="gone too">
            </body>
            """);
        Server.Route("/known-missing.png", "not found", "text/plain", status: 404);
        await Page.Resources.MarkAsync();

        await Page.GotoAsync(Server.Url("/broken"));

        var report = await Page.Resources.BrokenAsync();
        Assert.IsTrue(report.Resources.Any(r => r.Url.EndsWith("/missing.png") && r.Status == 404), report.ToString());

        var ignored = await Page.Resources.BrokenAsync(new Regex("known-missing"));
        Assert.IsFalse(ignored.Resources.Any(r => r.Url.Contains("known-missing")));
        await Assert.ThrowsExactlyAsync<AssertionException>(() => Assertions.Expect(Page).ToHaveNoBrokenResourcesAsync(timeout: 500));
    }

    [TestMethod]
    public async Task CleanPage_PassesNoBrokenResourcesAssertion()
    {
        Server.Route("/clean", "<!doctype html><body><h1>Clean</h1></body>");
        await Page.GotoAsync(Server.Url("/clean"));

        await Assertions.Expect(Page).ToHaveNoBrokenResourcesAsync();
    }

    [TestMethod]
    public async Task ResourceBudget_IsEnforcedOnRequestsMadeAfterTheMark()
    {
        Server.Route("/heavy", """
            <!doctype html><body>
            <script src="/a.js"></script>
            <script src="/b.js"></script>
            </body>
            """);
        Server.Route("/a.js", new string('/', 4000) + "window.a=1;", "application/javascript");
        Server.Route("/b.js", new string('/', 4000) + "window.b=1;", "application/javascript");
        await Page.GotoAsync(Server.Url("/heavy"));

        await Page.Resources.MarkAsync();
        await Page.ReloadAsync();

        var strict = new ResourceBudget { MaxRequests = 1 };
        await Assert.ThrowsExactlyAsync<AssertionException>(() => Assertions.Expect(Page).ToMeetResourceBudgetAsync(strict, timeout: 1_000));

        var generous = new ResourceBudget { MaxRequests = 10, MaxTotalBytes = 10_000_000, MaxBytesByKind = new Dictionary<ResourceKind, long> { [ResourceKind.Script] = 10_000_000 } };
        await Assertions.Expect(Page).ToMeetResourceBudgetAsync(generous);
    }
}

[TestClass]
public class ThrottlingTests : BrowserTestBase
{
    private const string BusyScript = """
        () => { const start = performance.now(); let x = 0; for (let i = 0; i < 2_000_000; i++) { x += i; } return performance.now() - start; }
        """;

    // Timing on shared CI runners is noisy, so each measurement is the fastest of several runs. A slowdown that works
    // makes even the fastest throttled run clearly slower than the fastest unthrottled one.
    private async Task<double> FastestRunAsync()
    {
        var fastest = double.MaxValue;
        for (var i = 0; i < 7; i++)
        {
            fastest = Math.Min(fastest, await Page.EvaluateAsync<double>($"({BusyScript})()"));
        }

        return fastest;
    }

    [TestMethod]
    public async Task CpuThrottle_SlowsScriptsDownAndRestoresOnDispose()
    {
        Server.Route("/busy", "<!doctype html><body>busy</body>");
        await Page.GotoAsync(Server.Url("/busy"));
        var baseline = await FastestRunAsync();

        double throttled;
        await using (await Page.ThrottleAsync(cpuRate: CpuThrottling.MobileDefault))
        {
            throttled = await FastestRunAsync();
            Assert.IsTrue(throttled > baseline * 1.5, $"baseline {baseline:0.#} ms, throttled {throttled:0.#} ms");
        }

        var restored = await FastestRunAsync();
        Assert.IsTrue(restored < throttled * 0.67, $"throttled {throttled:0.#} ms, restored {restored:0.#} ms");
    }

    [TestMethod]
    public async Task NetworkThrottle_IsRemovedWhenTheScopeEnds()
    {
        Server.Route("/net", "<!doctype html><body>net</body>");
        await Page.GotoAsync(Server.Url("/net"));

        var scope = await Page.ThrottleAsync(new NetworkConditions(false, 300, 1000, 1000));
        await scope.DisposeAsync();
        await scope.DisposeAsync();

        await Page.ReloadAsync();
        Assert.AreEqual("net", await Page.TextContentAsync("body"));
    }
}

[TestClass]
public class Wcag22AuditTests : BrowserTestBase
{
    private static AccessibilityAuditOptions Wcag => new() { Contrast = false, Names = false, Aria = false, Wcag22 = true };

    [TestMethod]
    public async Task SmallIsolatedTarget_PassesTheSpacingException()
    {
        // WCAG 2.5.8 accepts an undersized target when no other target lies inside its 24 px circle.
        await SetHtmlAsync("""
            <!doctype html><body style="margin:40px">
            <button style="width:10px;height:10px;padding:0;border:0" aria-label="tiny">x</button>
            </body>
            """);

        var report = await Page.Accessibility.AuditAsync(Wcag);

        Assert.IsFalse(report.Of(AccessibilityRule.TargetSize).Any(), report.ToString());
    }

    [TestMethod]
    public async Task SmallTargetCrowdedByAnother_FailsTargetSize_AndSpacedOnesPass()
    {
        await SetHtmlAsync("""
            <!doctype html><body style="margin:40px">
            <button style="width:10px;height:10px;padding:0;border:0" aria-label="a">a</button>
            <button style="width:10px;height:10px;padding:0;border:0;margin-left:4px" aria-label="b">b</button>
            <button style="width:10px;height:10px;padding:0;border:0;margin:200px 0 0 0" aria-label="c">c</button>
            </body>
            """);

        var report = await Page.Accessibility.AuditAsync(Wcag);

        var flagged = report.Of(AccessibilityRule.TargetSize).Select(v => v.Selector).ToArray();
        Assert.AreEqual(2, flagged.Length, report.ToString());
    }

    [TestMethod]
    public async Task FocusableElementUnderAFullScreenOverlay_IsNotObscuredFailure()
    {
        await SetHtmlAsync("""
            <!doctype html><body style="margin:0">
            <button style="width:120px;height:60px" aria-label="under">under</button>
            <div style="position:fixed;inset:0;background:white"></div>
            </body>
            """);

        var report = await Page.Accessibility.AuditAsync(Wcag);

        Assert.IsTrue(report.Of(AccessibilityRule.FocusNotObscured).Any(), report.ToString());
    }

    [TestMethod]
    public async Task WcagChecks_AreOffByDefault()
    {
        await SetHtmlAsync("""<!doctype html><body><button style="width:5px;height:5px;padding:0;border:0" aria-label="x">x</button></body>""");

        var report = await Page.Accessibility.AuditAsync(new AccessibilityAuditOptions { Contrast = false, Names = false, Aria = false });

        Assert.IsFalse(report.Of(AccessibilityRule.TargetSize).Any());
    }
}

[TestClass]
public class CspCookieAndArtifactTests : BrowserTestBase
{
    [TestMethod]
    public async Task InlineScriptBlockedByCsp_IsCaptured()
    {
        Server.Route("/csp", """
            <!doctype html><head><meta http-equiv="Content-Security-Policy" content="script-src 'self'"></head>
            <body><script>window.ran = true;</script></body>
            """);
        await Page.Security.StartAsync();

        await Page.GotoAsync(Server.Url("/csp"));

        await Assert.ThrowsExactlyAsync<AssertionException>(() => Assertions.Expect(Page).ToHaveNoCspViolationsAsync(timeout: 3_000));
        Assert.IsTrue(Page.Security.CspViolations.Count >= 1);
    }

    [TestMethod]
    public async Task CspAssertion_RequiresTheMonitorToBeStarted()
    {
        await SetHtmlAsync("<!doctype html><body>no monitor</body>");

        await Assert.ThrowsExactlyAsync<WebwrightException>(() => Assertions.Expect(Page).ToHaveNoCspViolationsAsync(timeout: 500));
    }

    [TestMethod]
    public async Task CookieWithoutHttpOnly_IsFlaggedByItsSessionName()
    {
        Server.Route("/login", "<!doctype html><body>in</body>", setCookie: "session_id=abc; Path=/");
        await Page.GotoAsync(Server.Url("/login"));

        var report = await Page.Security.CookieAttributesAsync();

        Assert.IsTrue(report.Violations.Any(v => v.Rule == CookieRule.SessionCookieScriptReadable && v.Name == "session_id"), report.ToString());
    }

    [TestMethod]
    public async Task TlsExpiry_ReadsTheServersCertificate()
    {
        await using var tls = new TlsTestServer("<!doctype html><body>secure</body>");

        var report = await TlsExpiry.CheckAsync(tls.Url);

        Assert.AreEqual("localhost", report.Host);
        Assert.IsTrue(report.NotAfter > report.NotBefore, report.ToString());
    }

    [TestMethod]
    public async Task FailingAssertion_SavesScreenshotHarAndTrace_WhenConfigured()
    {
        var directory = Path.Combine(Path.GetTempPath(), "webwright-artifacts-" + Guid.NewGuid().ToString("N"));
        Server.Route("/artifacts", "<!doctype html><title>Real title</title><body>content</body>");
        await Context.Tracing.StartAsync();
        await Page.GotoAsync(Server.Url("/artifacts"));

        Assertions.FailureArtifacts = new FailureArtifactOptions { Directory = directory };
        try
        {
            var failure = await Assert.ThrowsExactlyAsync<AssertionException>(() => Assertions.Expect(Page).ToHaveTitleAsync("Wrong title", timeout: 500));

            var files = failure.Attachments.Where(File.Exists).Select(Path.GetExtension).ToArray();
            CollectionAssert.Contains(files, ".png", failure.Message);
            CollectionAssert.Contains(files, ".har", failure.Message);
            CollectionAssert.Contains(files, ".html", failure.Message);
        }
        finally
        {
            Assertions.FailureArtifacts = null;
            await Context.Tracing.StopAsync();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
