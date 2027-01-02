namespace TNagy.Webwright.Tests.Unit;

[TestClass]
public class SecurityHeaderLogicTests
{
    private const string Https = "https://shop.example/";

    private static IReadOnlyDictionary<string, string> Strong() => new Dictionary<string, string>
    {
        ["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains",
        ["Content-Security-Policy"] = "default-src 'self'; script-src 'self' 'nonce-abc'",
        ["X-Content-Type-Options"] = "nosniff",
        ["X-Frame-Options"] = "DENY",
        ["Referrer-Policy"] = "strict-origin-when-cross-origin",
    };

    private static string[] Headers(SecurityHeaderReport report) => report.Findings.Select(f => f.Header).ToArray();

    [TestMethod]
    public void StrongHeaders_Pass()
    {
        var report = SecurityHeaderAudit.Evaluate(Https, Strong());

        Assert.IsTrue(report.Passed, report.ToString());
    }

    [TestMethod]
    public void HeaderNames_AreMatchedWithoutRegardToCase()
    {
        var headers = new Dictionary<string, string>
        {
            ["strict-transport-security"] = "max-age=31536000",
            ["content-security-policy"] = "default-src 'self'",
            ["x-content-type-options"] = "nosniff",
            ["x-frame-options"] = "sameorigin",
            ["REFERRER-POLICY"] = "no-referrer",
        };

        Assert.IsTrue(SecurityHeaderAudit.Evaluate(Https, headers).Passed);
    }

    [TestMethod]
    public void MissingHeaders_AreReported_AndHstsOnlyOverHttps()
    {
        var overHttp = SecurityHeaderAudit.Evaluate("http://shop.example/", new Dictionary<string, string>());
        var overHttps = SecurityHeaderAudit.Evaluate(Https, new Dictionary<string, string>());

        CollectionAssert.DoesNotContain(Headers(overHttp), "Strict-Transport-Security");
        CollectionAssert.Contains(Headers(overHttps), "Strict-Transport-Security");
        CollectionAssert.AreEquivalent(
            new[] { "Content-Security-Policy", "X-Content-Type-Options", "X-Frame-Options", "Referrer-Policy" },
            Headers(overHttp).ToArray());
    }

    [TestMethod]
    public void Hsts_RejectsAShortMaxAge()
    {
        var headers = new Dictionary<string, string>(Strong()) { ["Strict-Transport-Security"] = "max-age=300" };

        var report = SecurityHeaderAudit.Evaluate(Https, headers);

        Assert.AreEqual("Strict-Transport-Security", report.Findings.Single().Header, report.ToString());
    }

    [TestMethod]
    public void Csp_FlagsUnsafeInlineUnlessANonceOrHashIsPresent()
    {
        var headers = Strong();
        var unsafeInline = new Dictionary<string, string>(headers) { ["Content-Security-Policy"] = "script-src 'self' 'unsafe-inline'" };
        var hashed = new Dictionary<string, string>(headers) { ["Content-Security-Policy"] = "script-src 'self' 'unsafe-inline' 'sha256-abc='" };
        var eval = new Dictionary<string, string>(headers) { ["Content-Security-Policy"] = "script-src 'self' 'unsafe-eval'" };

        Assert.AreEqual("Content-Security-Policy", SecurityHeaderAudit.Evaluate(Https, unsafeInline).Findings.Single().Header);
        Assert.IsTrue(SecurityHeaderAudit.Evaluate(Https, hashed).Passed);
        Assert.IsTrue(SecurityHeaderAudit.Evaluate(Https, eval).Findings.Single().Message.Contains("unsafe-eval"));
    }

    [TestMethod]
    public void Framing_AcceptsFrameAncestorsOrDenyOrSameOrigin_AndRejectsAllowFrom()
    {
        var withoutXfo = new Dictionary<string, string>(Strong());
        withoutXfo.Remove("X-Frame-Options");
        var withAncestors = new Dictionary<string, string>(withoutXfo)
        {
            ["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'none'",
        };
        var allowFrom = new Dictionary<string, string>(Strong()) { ["X-Frame-Options"] = "ALLOW-FROM https://partner.example" };

        Assert.IsTrue(SecurityHeaderAudit.Evaluate(Https, withAncestors).Passed);
        Assert.AreEqual("X-Frame-Options", SecurityHeaderAudit.Evaluate(Https, withoutXfo).Findings.Single().Header);
        Assert.AreEqual("X-Frame-Options", SecurityHeaderAudit.Evaluate(Https, allowFrom).Findings.Single().Header);
    }

    [TestMethod]
    public void ReferrerPolicy_RejectsUnsafeUrl()
    {
        var headers = new Dictionary<string, string>(Strong()) { ["Referrer-Policy"] = "no-referrer-when-downgrade, unsafe-url" };

        Assert.AreEqual("Referrer-Policy", SecurityHeaderAudit.Evaluate(Https, headers).Findings.Single().Header);
    }

    [TestMethod]
    public void InformationDisclosure_FlagsTechnologyAndVersion()
    {
        var headers = new Dictionary<string, string>(Strong())
        {
            ["X-Powered-By"] = "Express",
            ["Server"] = "nginx/1.25.3",
        };

        var report = SecurityHeaderAudit.Evaluate(Https, headers);

        CollectionAssert.AreEquivalent(new[] { "X-Powered-By", "Server" }, Headers(report).ToArray(), report.ToString());
    }

    [TestMethod]
    public void OptionalHeaders_AreOnlyRequiredWhenAsked()
    {
        Assert.IsTrue(SecurityHeaderAudit.Evaluate(Https, Strong()).Passed);

        var report = SecurityHeaderAudit.Evaluate(Https, Strong(), new SecurityHeaderOptions { PermissionsPolicy = true, CrossOriginOpenerPolicy = true });

        CollectionAssert.AreEquivalent(new[] { "Permissions-Policy", "Cross-Origin-Opener-Policy" }, Headers(report).ToArray(), report.ToString());
    }
}

[TestClass]
public class TotalBlockingTimeLogicTests
{
    [TestMethod]
    public void TotalBlockingTime_SumsThePartBeyond50Ms_AfterFirstPaint()
    {
        var report = new WebVitalsReport(null, 0, null, Fcp: 80, null, 1, 100, 1, 1)
        {
            LongTasks = [new LongTask(50, 200), new LongTask(100, 120), new LongTask(300, 40)],
        };

        // The task at 50 ms starts before first paint, so it is left out. The 40 ms task is under the threshold.
        Assert.AreEqual(70, report.TotalBlockingTime, 0.001);
        Assert.AreEqual(3, report.LongTaskCount);
    }

    [TestMethod]
    public void TotalBlockingTime_CountsEveryTask_WhenNoPaintWasObserved()
    {
        var report = new WebVitalsReport(null, 0, null, null, null, 1, 100, 1, 1)
        {
            LongTasks = [new LongTask(50, 200)],
        };

        Assert.AreEqual(150, report.TotalBlockingTime, 0.001);
    }

    [TestMethod]
    public void Budget_ChecksBlockingTimeAndLongTaskCount()
    {
        var report = new WebVitalsReport(null, 0, null, Fcp: 10, null, 1, 100, 1, 1)
        {
            LongTasks = [new LongTask(20, 250)],
        };

        var violations = new PerformanceBudget { TotalBlockingTime = 150, LongTaskCount = 0 }.Check(report);

        CollectionAssert.AreEquivalent(new[] { "TotalBlockingTime", "LongTaskCount" }, violations.Select(v => v.Metric).ToArray());
    }
}
