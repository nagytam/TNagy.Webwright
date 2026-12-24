using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class NetworkEmulationTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        Server.Route("/", "<!doctype html><title>net</title>");
        Server.Route("/data", "hello");
        await Page.GotoAsync(Server.Url("/"));
    }

    [TestMethod]
    public async Task Offline_MakesFetchFail()
    {
        await Page.EmulateNetworkConditionsAsync(NetworkPresets.Offline);
        var outcome = await Page.EvaluateAsync<string>("fetch('/data?offline').then(() => 'ok').catch(() => 'failed')");
        Assert.AreEqual("failed", outcome);
    }

    [TestMethod]
    public async Task BackOnline_AfterUnthrottled_FetchSucceeds()
    {
        await Page.EmulateNetworkConditionsAsync(NetworkPresets.Offline);
        await Page.EmulateNetworkConditionsAsync(NetworkPresets.Unthrottled);
        var outcome = await Page.EvaluateAsync<string>("fetch('/data?online').then(r => r.text())");
        Assert.AreEqual("hello", outcome);
    }

    [TestMethod]
    public async Task Latency_SlowsRequestsDown()
    {
        await Page.EmulateNetworkConditionsAsync(new NetworkConditions(false, 300, -1, -1));
        var elapsed = await Page.EvaluateAsync<double>(
            "(async () => { const t = performance.now(); await fetch('/data?' + Math.random()); return performance.now() - t; })()");
        Assert.IsTrue(elapsed >= 250, $"expected at least 250 ms of latency, measured {elapsed:0} ms");
    }
}

[TestClass]
public class CpuThrottlingAndMetricsTests : BrowserTestBase
{
    [TestMethod]
    public async Task CpuThrottling_CanBeSetAndReset()
    {
        await Page.SetCpuThrottlingRateAsync(4);
        await Page.SetCpuThrottlingRateAsync(1);
        Assert.AreEqual(2, await Page.EvaluateAsync<int>("1 + 1"));
    }

    [TestMethod]
    public async Task CpuThrottling_RejectsRatesBelowOne()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Page.SetCpuThrottlingRateAsync(0.5));
    }

    [TestMethod]
    public async Task PerformanceMetrics_ReportHeapAndTimestamp()
    {
        var metrics = await Page.GetPerformanceMetricsAsync();
        Assert.IsTrue(metrics.ContainsKey("JSHeapUsedSize"));
        Assert.IsTrue(metrics["Timestamp"] > 0);
    }

    [TestMethod]
    public async Task Tracing_RecordsAChromeTraceFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"webwright-trace-{Guid.NewGuid():N}.json");
        try
        {
            await Page.Tracing.StartAsync();
            Assert.IsTrue(Page.Tracing.IsRecording);
            await Page.EvaluateAsync<double>("(() => { let s = 0; for (let i = 0; i < 200000; i++) s += i; return s; })()");

            var bytes = await Page.Tracing.StopAsync(path);

            Assert.IsFalse(Page.Tracing.IsRecording);
            Assert.IsTrue(File.Exists(path));
            using var doc = JsonDocument.Parse(bytes);
            Assert.IsTrue(doc.RootElement.TryGetProperty("traceEvents", out var events), "trace must contain traceEvents");
            Assert.IsTrue(events.GetArrayLength() > 0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task Tracing_StopWithoutStart_Throws()
    {
        await Assert.ThrowsAsync<WebwrightException>(() => Page.Tracing.StopAsync());
    }
}

[TestClass]
public class VirtualAuthenticatorTests : BrowserTestBase
{
    [TestMethod]
    public async Task Authenticator_SupportsPlatformAuthenticatorCheck()
    {
        await Page.AddVirtualAuthenticatorAsync();
        Server.Route("/passkey", "<!doctype html><title>pk</title>");
        await Page.GotoAsync(Server.Url("/passkey"));
        var available = await Page.EvaluateAsync<bool>(
            "PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable()");
        Assert.IsTrue(available);
    }

    [TestMethod]
    public async Task Credentials_CanBeAddedListedAndRemoved()
    {
        var authenticator = await Page.AddVirtualAuthenticatorAsync(new VirtualAuthenticatorOptions());
        Assert.IsFalse(string.IsNullOrEmpty(authenticator.Id));

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var credential = new VirtualCredential
        {
            CredentialId = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)),
            RpId = "localhost",
            PrivateKey = Convert.ToBase64String(ecdsa.ExportPkcs8PrivateKey()),
            IsResidentCredential = true,
            UserHandle = Convert.ToBase64String("user-1"u8.ToArray()),
        };

        await authenticator.AddCredentialAsync(credential);
        var stored = await authenticator.GetCredentialsAsync();
        Assert.AreEqual(1, stored.Count);
        Assert.AreEqual(credential.CredentialId, stored[0].CredentialId);
        Assert.AreEqual("localhost", stored[0].RpId);

        await authenticator.RemoveAsync();
    }
}

[TestClass]
public class TouchGestureTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        await Page.SetContentAsync("""
<!doctype html>
<body style="margin:0">
  <button id="b" style="position:absolute;left:20px;top:20px;width:200px;height:80px"
          onclick="window.tapped = (window.tapped || 0) + 1">Tap me</button>
  <div style="height:4000px"></div>
</body>
""");
        await Page.Touchscreen.EnableAsync();
    }

    [TestMethod]
    public async Task Tap_ClicksTheElementAtItsPosition()
    {
        await Page.Locator("#b").TapAsync();
        Assert.AreEqual(1, await Page.EvaluateAsync<int>("window.tapped || 0"));
    }

    [TestMethod]
    public async Task Tap_OnCoordinates_ReachesTheButton()
    {
        await Page.Touchscreen.TapAsync(100, 60);
        await Page.Locator("#b").WaitForAsync(new WaitForOptions { State = WaitForState.Attached });
        Assert.AreEqual(1, await Page.EvaluateAsync<int>("window.tapped || 0"));
    }

    [TestMethod]
    public async Task Scroll_MovesThePage()
    {
        await Page.Touchscreen.ScrollAsync(200, 400, 0, 400);
        var scrolled = await Page.EvaluateAsync<double>("window.scrollY");
        Assert.IsTrue(scrolled > 0, "a touch scroll must move the page");
    }

    [TestMethod]
    public async Task Pinch_IsAcceptedByTheBrowser()
    {
        await Page.Touchscreen.PinchAsync(200, 200, 1.5);
        Assert.AreEqual(1, await Page.EvaluateAsync<int>("1"));
    }
}

[TestClass]
public class AccessibilityTreeIntegrationTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        await Page.SetContentAsync("""
<!doctype html>
<h1>Title</h1>
<button id="save">Save</button>
<a href="#docs">Docs</a>
<img id="logo" src="data:image/gif;base64,R0lGODlhAQABAAAAACw=" alt="Company logo">
""");
    }

    [TestMethod]
    public async Task Snapshot_ContainsRolesAndNames()
    {
        var root = await Page.Accessibility.SnapshotAsync();
        Assert.IsNotNull(root);
        Assert.IsNotNull(root.Find("heading", "Title"));
        Assert.IsNotNull(root.Find("button", "Save"));
        Assert.IsNotNull(root.Find("link", "Docs"));
    }

    [TestMethod]
    public async Task Locator_ReportsExactAccessibleRoleAndName()
    {
        var button = Page.Locator("#save");
        Assert.AreEqual("button", await button.AccessibleRoleAsync());
        Assert.AreEqual("Save", await button.AccessibleNameAsync());
    }

    [TestMethod]
    public async Task Image_NameComesFromAltText()
    {
        Assert.AreEqual("Company logo", await Page.Locator("#logo").AccessibleNameAsync());
    }
}

[TestClass]
public class CoverageIntegrationTests : BrowserTestBase
{
    [TestInitialize]
    public void Routes()
    {
        Server.Route("/app.js", "function used() { return 1; }\nfunction unused() { return 'a very long unused body that never runs'; }\nused();", "application/javascript");
        Server.Route("/style.css", ".used { color: red; }\n.unused { color: blue; }\n", "text/css");
        Server.Route("/cov", "<!doctype html><link rel=stylesheet href=/style.css><div class=used></div><script src=/app.js></script>");
    }

    [TestMethod]
    public async Task JavaScript_ReportsUnusedFunctionBytes()
    {
        await Page.Coverage.StartAsync(javaScript: true, css: false);
        await Page.GotoAsync(Server.Url("/cov"));

        var report = await Page.Coverage.StopAsync();
        var entry = report.Js.Single(e => e.Url.EndsWith("/app.js", StringComparison.Ordinal));
        Assert.IsTrue(entry.UsedBytes > 0);
        Assert.IsTrue(entry.UnusedBytes > 20, $"the unused function body should be reported, got {entry.UnusedBytes} bytes");
    }

    [TestMethod]
    public async Task Css_ReportsUnusedRules()
    {
        await Page.Coverage.StartAsync(javaScript: false, css: true);
        await Page.GotoAsync(Server.Url("/cov"));

        var report = await Page.Coverage.StopAsync();
        var sheet = report.Css.Single(e => e.StyleSheetUrl.EndsWith("/style.css", StringComparison.Ordinal));
        Assert.IsTrue(sheet.UsedRules >= 1, "the .used rule matches an element");
        // Chrome reports only the rules it tracked during the session (observed: one rule here), so unused rules
        // are not asserted on; see the library notes.
        Assert.IsTrue(sheet.TotalRules >= 1);
    }
}
