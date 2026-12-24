using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class AccessibilityAuditTests : BrowserTestBase
{
    [TestMethod]
    public async Task Contrast_ReportsOnlyUnreadableText()
    {
        await SetHtmlAsync("""
            <body style="background:#fff">
              <p id="faint" style="color:#aaa">faint text</p>
              <p id="dark" style="color:#222">dark text</p>
              <p id="large" style="color:#888;font-size:32px">large grey text</p>
              <div style="background:#000"><p id="onblack" style="color:oklch(0.3 0 0)">dark on black</p></div>
              <p id="hidden" style="color:#eee;display:none">hidden</p>
              <p id="gradient" style="color:#eee;background-image:linear-gradient(red, blue)">on a gradient</p>
            </body>
            """);

        var report = await Page.Accessibility.AuditAsync(new AccessibilityAuditOptions { Names = false, Aria = false });

        CollectionAssert.AreEquivalent(new[] { "#faint", "#onblack" }, report.Violations.Select(v => v.Selector).ToArray(), report.ToString());

        var enhanced = await Page.Accessibility.AuditAsync(new AccessibilityAuditOptions { Names = false, Aria = false, Enhanced = true });
        Assert.IsTrue(enhanced.Violations.Any(v => v.Selector == "#large"), enhanced.ToString());
    }

    [TestMethod]
    public async Task MissingNames_UsesTheBrowsersNameComputation()
    {
        await SetHtmlAsync("""
            <button id="empty"></button>
            <button id="labelled" aria-label="Close"></button>
            <img id="noalt" src="data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7" width="20" height="20">
            <img id="decorative" alt="" src="data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7">
            <input id="unlabelled">
            <label for="ok">Name</label><input id="ok">
            <a id="iconlink" href="/x"><span></span></a>
            """);

        var report = await Page.Accessibility.AuditAsync(new AccessibilityAuditOptions { Contrast = false, Aria = false });

        CollectionAssert.AreEquivalent(
            new[] { "#empty", "#noalt", "#unlabelled", "#iconlink" },
            report.Of(AccessibilityRule.MissingName).Select(v => v.Selector).ToArray(),
            report.ToString());
    }

    [TestMethod]
    public async Task Aria_ReportsEachKindOfMisuse()
    {
        await SetHtmlAsync("""
            <div id="role" role="buton">x</div>
            <div id="attr" aria-lable="x">x</div>
            <div id="value" aria-hidden="yes">x</div>
            <div id="ref" aria-labelledby="nowhere">x</div>
            <div id="required" role="checkbox">x</div>
            <div aria-hidden="true"><button id="focus">Hidden but focusable</button></div>
            <div role="checkbox" aria-checked="false">fine</div>
            <input type="checkbox" role="switch" aria-label="fine">
            <button aria-expanded="false" aria-controls="later">fine</button>
            """);

        var report = await Page.Accessibility.AuditAsync(new AccessibilityAuditOptions { Contrast = false, Names = false });

        var found = report.Violations.Select(v => $"{v.Rule} {v.Selector}").ToArray();
        CollectionAssert.AreEquivalent(
            new[]
            {
                "AriaInvalidRole #role", "AriaUnknownAttribute #attr", "AriaInvalidValue #value",
                "AriaBrokenReference #ref", "AriaMissingRequiredAttribute #required", "AriaHiddenFocusable #focus",
            },
            found,
            report.ToString());
    }

    [TestMethod]
    public async Task CleanPage_Passes()
    {
        await SetHtmlAsync("<main><h1>Title</h1><button>Save</button></main>");

        var report = await Page.Accessibility.AuditAsync();

        Assert.IsTrue(report.Passed, report.ToString());
    }
}

[TestClass]
public class PerformanceAuditTests : BrowserTestBase
{
    [TestMethod]
    public async Task WebVitals_MeasuresPaintShiftAndInteraction()
    {
        Server.Route("/vitals", """
            <!doctype html><body style="margin:0">
            <div id="spacer"></div>
            <h1 id="headline" style="font-size:48px">A large headline for the largest paint</h1>
            <button id="slow">Slow</button>
            <script>
              document.getElementById('slow').addEventListener('click', () => {
                const end = performance.now() + 120;
                while (performance.now() < end) {}
              });
            </script>
            """);
        await Page.WebVitals.StartAsync();
        await Page.GotoAsync(Server.Url("/vitals"));

        var before = await Page.WebVitals.ReadAsync();
        Assert.IsNull(before.Inp, "no interaction has happened yet");
        Assert.AreEqual(0, before.Cls);
        Assert.IsTrue(before.Lcp > 0, "LCP should be observed");
        Assert.AreEqual("h1#headline", before.LcpElement);
        Assert.IsTrue(before.Fcp > 0 && before.Ttfb > 0 && before.TransferBytes > 0 && before.DomNodes > 3 && before.JsHeapBytes > 0);

        await Page.EvaluateAsync<bool>("new Promise(r => setTimeout(() => { document.getElementById('spacer').style.height = '300px'; r(true); }, 100))");
        await Page.WaitForFunctionAsync("window.__webwrightVitals().cls > 0");
        await Page.Locator("#slow").ClickAsync();
        await Page.WaitForFunctionAsync("window.__webwrightVitals().inp >= 100");

        var after = await Page.WebVitals.ReadAsync();
        Assert.IsTrue(after.Cls > 0.05, $"CLS was {after.Cls}");
        Assert.IsTrue(after.Inp >= 100, $"INP was {after.Inp}");

        var violations = new PerformanceBudget { Inp = 50, Cls = 10, DomNodes = 1 }.Check(after);
        CollectionAssert.AreEquivalent(new[] { "Inp", "DomNodes" }, violations.Select(v => v.Metric).ToArray());
    }

    [TestMethod]
    public void Budget_TreatsAnUnmeasuredMetricAsAViolation()
    {
        var report = new WebVitalsReport(null, 0, null, null, null, 1, 100, 1, 1);

        var violations = new PerformanceBudget { Lcp = 2500, TransferBytes = 1000 }.Check(report);

        Assert.AreEqual(1, violations.Count);
        Assert.IsNull(violations[0].Actual);
    }

    [TestMethod]
    public async Task CpuProfile_FindsTheBusyFunction()
    {
        await Page.CpuProfiler.StartAsync(200);
        await Page.EvaluateAsync<bool>("(function burnCpu() { const end = performance.now() + 250; let x = 0; while (performance.now() < end) { for (let i = 0; i < 10000; i++) x += i; } return true; })()");
        var profile = await Page.CpuProfiler.StopAsync();

        var busy = profile.Functions.Single(f => f.FunctionName == "burnCpu");
        Assert.IsTrue(busy.SelfTimeMs > 50, $"self time was {busy.SelfTimeMs} ms of {profile.DurationMs}");

        var path = Path.Combine(Path.GetTempPath(), $"webwright-{Guid.NewGuid():N}.cpuprofile");
        try
        {
            await profile.SaveAsync(path);
            StringAssert.Contains(await File.ReadAllTextAsync(path), "burnCpu");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task DetectLeaks_ReportsRetainedObjectsAndDetachedNodesOnly()
    {
        await SetHtmlAsync("<div></div>");
        await Page.EvaluateAsync<bool>("""
            window.kept = [];
            window.LeakyThing = class LeakyThing {};
            window.ShortLived = class ShortLived {};
            true
            """);

        var report = await Page.HeapProfiler.DetectLeaksAsync(async () =>
            await Page.EvaluateAsync<bool>("kept.push(new LeakyThing(), document.createElement('article')); new ShortLived(); true"));

        var leaked = report.Suspects.SingleOrDefault(s => s.Name == "LeakyThing");
        Assert.IsNotNull(leaked, string.Join(", ", report.Suspects.Select(s => s.Name)));
        Assert.AreEqual(5, leaked.CountDelta);
        Assert.IsTrue(report.Suspects.Any(s => s.Name.StartsWith("Detached ", StringComparison.Ordinal) && s.Name.Contains("article", StringComparison.OrdinalIgnoreCase)),
            string.Join(", ", report.Suspects.Select(s => s.Name)));
        Assert.IsFalse(report.Suspects.Any(s => s.Name == "ShortLived"));
    }
}

[TestClass]
public class SecurityAuditTests : BrowserTestBase
{
    [TestMethod]
    public async Task ReportsContentSecurityPolicyViolations()
    {
        Server.Route("/csp", """<!doctype html><meta http-equiv="Content-Security-Policy" content="img-src 'none'"><img src="/blocked.png">""");
        await Page.Security.StartAsync();
        await Page.GotoAsync(Server.Url("/csp"));

        var issue = await Page.Security.WaitForIssueAsync(i => i.Kind == SecurityIssueKind.ContentSecurityPolicy);

        StringAssert.EndsWith(issue.Url, "/blocked.png");
        Assert.AreEqual("img-src", issue.Detail);
    }

    [TestMethod]
    public async Task ReportsRejectedCookies()
    {
        Server.Route("/cookie", "<!doctype html>", setCookie: "tracker=1; SameSite=None");
        await Page.Security.StartAsync();
        await Page.GotoAsync(Server.Url("/cookie"));

        var issue = await Page.Security.WaitForIssueAsync(i => i.Kind == SecurityIssueKind.Cookie);

        Assert.AreEqual("tracker", issue.CookieName);
        StringAssert.Contains(issue.Detail, "ExcludeSameSiteNoneInsecure");
    }

    [TestMethod]
    public async Task ReportsCertificateDetailsAndMixedContent()
    {
        // A .invalid host never resolves, so nothing leaves the machine; the browser judges the URL before requesting it.
        await using var server = new TlsTestServer("""<!doctype html><title>secure</title><script src="http://insecure.invalid/app.js"></script>""");
        await Page.Security.StartAsync();
        await Page.Security.SetIgnoreCertificateErrorsAsync(true);
        await Page.GotoAsync(server.Url);

        var certificate = Page.Security.CertificateFor(server.Url);
        Assert.IsNotNull(certificate);
        Assert.AreEqual("webwright.test", certificate.SubjectName);
        CollectionAssert.Contains(certificate.SubjectAlternativeNames.ToArray(), "localhost");
        StringAssert.StartsWith(certificate.Protocol, "TLS");
        Assert.IsTrue(certificate.ValidFrom < DateTimeOffset.UtcNow && certificate.ValidTo > DateTimeOffset.UtcNow);

        var issue = await Page.Security.WaitForIssueAsync(i => i.Kind == SecurityIssueKind.MixedContent);
        Assert.AreEqual("http://insecure.invalid/app.js", issue.Url);
        Assert.AreEqual("MixedContentBlocked", issue.Detail);
    }
}

[TestClass]
public class InspectionTests : BrowserTestBase
{
    [TestMethod]
    public async Task Css_ReportsComputedStyleMatchedRulesAndForcedStates()
    {
        Server.Route("/site.css", "#box { color: rgb(1, 2, 3) !important; }\n.a:hover { width: 77px; }", "text/css");
        Server.Route("/css", """<!doctype html><link rel="stylesheet" href="/site.css"><div id="box" class="a" style="height: 5px">x</div>""");
        await Page.GotoAsync(Server.Url("/css"));
        var box = Page.Locator("#box");

        var computed = await Page.Css.ComputedStyleAsync(box);
        Assert.AreEqual("rgb(1, 2, 3)", computed["color"]);

        var rules = await Page.Css.MatchedRulesAsync(box);
        var rule = rules.Single(r => r.Selector == "#box");
        Assert.AreEqual(Server.Url("/site.css"), rule.StyleSheetUrl);
        Assert.AreEqual(1, rule.Line);
        Assert.AreEqual(new CssProperty("color", "rgb(1, 2, 3)", true), rule.Properties.Single());
        Assert.AreEqual("5px", rules.Single(r => r.Origin == "inline").Properties.Single().Value);
        Assert.IsTrue(rules.Any(r => r.Origin == "user-agent" && r.Selector.Contains("div")));
        Assert.IsFalse(rules.Any(r => r.Selector == ".a:hover"));

        await Page.Css.ForcePseudoStateAsync(box, ["hover"]);
        Assert.AreEqual("77px", (await Page.Css.ComputedStyleAsync(box))["width"]);
        Assert.IsTrue((await Page.Css.MatchedRulesAsync(box)).Any(r => r.Selector == ".a:hover"));

        await Page.Css.ForcePseudoStateAsync(box, []);
        Assert.AreNotEqual("77px", (await Page.Css.ComputedStyleAsync(box))["width"]);
    }

    [TestMethod]
    public async Task DomBreakpoints_RecordTheScriptThatChangedTheElement()
    {
        Server.Route("/dom.js", """
            function rename() { document.getElementById('t').setAttribute('data-x', '1'); }
            function grow() { document.getElementById('t').append(document.createElement('b')); }
            function drop() { document.getElementById('t').remove(); }
            """, "text/javascript");
        Server.Route("/dom", """<!doctype html><div id="t"></div><script src="/dom.js"></script>""");
        await Page.GotoAsync(Server.Url("/dom"));
        var target = Page.Locator("#t");
        await Page.DomBreakpoints.SetAsync(target, DomBreakpointType.AttributeModified);
        await Page.DomBreakpoints.SetAsync(target, DomBreakpointType.SubtreeModified);
        await Page.DomBreakpoints.SetAsync(target, DomBreakpointType.NodeRemoved);

        // The page resumes by itself, so these evaluations return.
        await Page.EvaluateAsync<bool>("rename(); true");
        await Page.EvaluateAsync<bool>("grow(); true");
        await Page.EvaluateAsync<bool>("drop(); true");

        var hits = Page.DomBreakpoints.Hits;
        CollectionAssert.AreEqual(
            new[] { DomBreakpointType.AttributeModified, DomBreakpointType.SubtreeModified, DomBreakpointType.NodeRemoved },
            hits.Select(h => h.Type).ToArray());
        var frame = hits[0].Stack[0];
        Assert.AreEqual("rename", frame.FunctionName);
        Assert.AreEqual(Server.Url("/dom.js"), frame.Url);
        Assert.AreEqual(1, frame.LineNumber);
    }

    [TestMethod]
    public async Task DomBreakpoints_StopRecordingAfterClear()
    {
        await SetHtmlAsync("<div id='t'></div>");
        await Page.DomBreakpoints.SetAsync(Page.Locator("#t"), DomBreakpointType.AttributeModified);
        await Page.EvaluateAsync<bool>("document.getElementById('t').id === 't' && (document.getElementById('t').title = 'a', true)");
        await Page.DomBreakpoints.WaitForHitAsync();

        await Page.DomBreakpoints.ClearAsync();
        await Page.EvaluateAsync<bool>("document.getElementById('t').title = 'b'; true");

        Assert.AreEqual(1, Page.DomBreakpoints.Hits.Count);

        // Setting another breakpoint must not bring the cleared one back.
        await Page.DomBreakpoints.SetAsync(Page.Locator("#t"), DomBreakpointType.NodeRemoved);
        await Page.EvaluateAsync<bool>("document.getElementById('t').title = 'c'; true");
        Assert.AreEqual(1, Page.DomBreakpoints.Hits.Count);
    }
}
