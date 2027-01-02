namespace TNagy.Webwright.Tests.Unit;

[TestClass]
public class ResourceBudgetLogicTests
{
    private const string Site = "shop.example";

    private static ObservedResource Res(string url, ResourceKind kind, long bytes) => new(url, kind, bytes);

    [TestMethod]
    public void Totals_AreSummedAndSplitByFirstAndThirdParty()
    {
        var resources = new[]
        {
            Res("https://shop.example/app.js", ResourceKind.Script, 100),
            Res("https://cdn.shop.example/logo.png", ResourceKind.Image, 50),
            Res("https://ads.tracker.test/pixel.gif", ResourceKind.Image, 30),
        };

        var report = ResourceBudgetAudit.Evaluate(resources, Site, new ResourceBudget());

        Assert.AreEqual(180, report.TotalBytes);
        Assert.AreEqual(3, report.Requests);
        Assert.AreEqual(30, report.ThirdPartyBytes, "cdn.shop.example is a subdomain of the site, so it is first-party");
        Assert.AreEqual(100, report.BytesByKind[ResourceKind.Script]);
        Assert.IsTrue(report.Passed, "an empty budget checks nothing");
    }

    [TestMethod]
    public void Limits_ProduceViolationsWithTheMeasuredValue()
    {
        var resources = new[]
        {
            Res("https://shop.example/app.js", ResourceKind.Script, 500_000),
            Res("https://ads.tracker.test/x.js", ResourceKind.Script, 200_000),
        };
        var budget = new ResourceBudget
        {
            MaxTotalBytes = 600_000,
            MaxRequests = 1,
            MaxThirdPartyBytes = 100_000,
            MaxBytesByKind = new Dictionary<ResourceKind, long> { [ResourceKind.Script] = 600_000 },
        };

        var report = ResourceBudgetAudit.Evaluate(resources, Site, budget);

        CollectionAssert.AreEquivalent(
            new[] { "TotalBytes", "Requests", "ThirdPartyBytes", "ScriptBytes" },
            report.Violations.Select(v => v.Metric).ToArray());
        Assert.AreEqual(700_000, report.Violations.Single(v => v.Metric == "TotalBytes").Actual);
    }

    [TestMethod]
    public void KindLimits_ApplyToTheKindOnly()
    {
        var resources = new[]
        {
            Res("https://shop.example/a.css", ResourceKind.Stylesheet, 10),
            Res("https://shop.example/b.js", ResourceKind.Script, 90),
        };
        var budget = new ResourceBudget { MaxBytesByKind = new Dictionary<ResourceKind, long> { [ResourceKind.Script] = 50 } };

        var report = ResourceBudgetAudit.Evaluate(resources, Site, budget);

        var violation = report.Violations.Single();
        Assert.AreEqual("ScriptBytes", violation.Metric);
        Assert.AreEqual(90, violation.Actual);
    }

    [TestMethod]
    public void ResourceTypes_AreMappedToKinds()
    {
        Assert.AreEqual(ResourceKind.Script, ResourceBudgetAudit.KindOf("Script"));
        Assert.AreEqual(ResourceKind.Stylesheet, ResourceBudgetAudit.KindOf("stylesheet"));
        Assert.AreEqual(ResourceKind.Image, ResourceBudgetAudit.KindOf("Image"));
        Assert.AreEqual(ResourceKind.Font, ResourceBudgetAudit.KindOf("Font"));
        Assert.AreEqual(ResourceKind.Other, ResourceBudgetAudit.KindOf("XHR"));
    }

    [TestMethod]
    public void FirstParty_IsTheSiteOrASubdomain_NotASuffixMatch()
    {
        Assert.IsTrue(ResourceBudgetAudit.IsFirstParty("https://shop.example/x", Site));
        Assert.IsTrue(ResourceBudgetAudit.IsFirstParty("https://img.shop.example/x", Site));
        Assert.IsFalse(ResourceBudgetAudit.IsFirstParty("https://notshop.example/x", Site));
        Assert.IsFalse(ResourceBudgetAudit.IsFirstParty("not a url", Site));
    }
}

[TestClass]
public class CookieAttributeLogicTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 2, 0, 0, 0, TimeSpan.Zero);

    private static Cookie Make(string name, bool? secure = true, bool? httpOnly = true, string? sameSite = "Lax", double? expires = null) =>
        new() { Name = name, Value = "v", Domain = "shop.example", Secure = secure, HttpOnly = httpOnly, SameSite = sameSite, Expires = expires };

    private static List<CookieRule> Rules(CookieAuditReport report) => report.Violations.Select(v => v.Rule).ToList();

    [TestMethod]
    public void WellFormedCookies_Pass()
    {
        var report = CookieAttributeAudit.Evaluate(
            [Make("theme"), Make("session_id")], "https://shop.example/", now: Now);

        Assert.IsTrue(report.Passed, report.ToString());
        Assert.AreEqual(2, report.CookiesChecked);
    }

    [TestMethod]
    public void MissingSecure_IsReportedOnlyOverHttps()
    {
        var cookie = Make("theme", secure: false);

        CollectionAssert.Contains(Rules(CookieAttributeAudit.Evaluate([cookie], "https://shop.example/", now: Now)), CookieRule.MissingSecure);
        CollectionAssert.DoesNotContain(Rules(CookieAttributeAudit.Evaluate([cookie], "http://localhost/", now: Now)), CookieRule.MissingSecure);
    }

    [TestMethod]
    public void SameSiteNone_NeedsSecure()
    {
        var report = CookieAttributeAudit.Evaluate([Make("ad", secure: false, sameSite: "None")], "http://localhost/", now: Now);

        CollectionAssert.Contains(Rules(report), CookieRule.SameSiteNoneWithoutSecure);
    }

    [TestMethod]
    public void SessionLikeCookies_MustBeHttpOnly_ByName()
    {
        var report = CookieAttributeAudit.Evaluate(
            [Make("AuthToken", httpOnly: false), Make("theme", httpOnly: false)], "https://shop.example/", now: Now);

        Assert.AreEqual(1, report.Violations.Count(v => v.Rule == CookieRule.SessionCookieScriptReadable));
        Assert.AreEqual("AuthToken", report.Violations.Single(v => v.Rule == CookieRule.SessionCookieScriptReadable).Name);
    }

    [TestMethod]
    public void LongLivedCookies_AreReportedAgainstTheLimit()
    {
        var twoYears = Now.AddDays(730).ToUnixTimeSeconds();
        var sessionCookie = -1.0;

        var report = CookieAttributeAudit.Evaluate(
            [Make("pref", expires: twoYears), Make("tmp", expires: sessionCookie)], "https://shop.example/", now: Now);

        Assert.AreEqual(1, report.Violations.Count(v => v.Rule == CookieRule.LifetimeTooLong));
        Assert.AreEqual("pref", report.Violations.Single().Name);
    }

    [TestMethod]
    public void IgnoredNames_AreLeftOut_IncludingPrefixPatterns()
    {
        var options = new CookieAuditOptions { IgnoreNames = ["legacy_*", "auth"] };
        var report = CookieAttributeAudit.Evaluate(
            [Make("legacy_one", secure: false), Make("auth", httpOnly: false), Make("theme", secure: false)],
            "https://shop.example/",
            options,
            Now);

        Assert.AreEqual(1, report.CookiesChecked);
        Assert.AreEqual("theme", report.Violations.Single().Name);
    }
}

[TestClass]
public class TlsExpiryLogicTests
{
    private static readonly DateTimeOffset NotBefore = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset NotAfter = new(2027, 2, 1, 0, 0, 0, TimeSpan.Zero);

    [TestMethod]
    public void FarFromExpiry_IsValid()
    {
        var report = TlsExpiry.Evaluate("shop.example", "CN=shop", "CN=ca", NotBefore, NotAfter, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));

        Assert.AreEqual(CertificateExpiryStatus.Valid, report.Status);
        Assert.IsTrue(report.Passed);
        Assert.IsTrue(report.DaysRemaining > 200);
    }

    [TestMethod]
    public void WithinTheWarningPeriod_IsExpiringSoon()
    {
        var report = TlsExpiry.Evaluate("shop.example", "CN=shop", "CN=ca", NotBefore, NotAfter, NotAfter.AddDays(-10), warnDays: 30);

        Assert.AreEqual(CertificateExpiryStatus.ExpiringSoon, report.Status);
        Assert.AreEqual(10, report.DaysRemaining);
        Assert.IsFalse(report.Passed);
    }

    [TestMethod]
    public void AfterExpiry_IsExpired_AndBeforeStart_IsNotYetValid()
    {
        var expired = TlsExpiry.Evaluate("h", "s", "i", NotBefore, NotAfter, NotAfter.AddSeconds(1));
        var early = TlsExpiry.Evaluate("h", "s", "i", NotBefore, NotAfter, NotBefore.AddSeconds(-1));

        Assert.AreEqual(CertificateExpiryStatus.Expired, expired.Status);
        Assert.AreEqual(CertificateExpiryStatus.NotYetValid, early.Status);
    }

    [TestMethod]
    public async Task NonHttpsUrls_AreRejectedBeforeAnyConnection()
    {
        var thrown = false;
        try
        {
            await TlsExpiry.CheckAsync("http://shop.example/");
        }
        catch (ArgumentException)
        {
            thrown = true;
        }

        Assert.IsTrue(thrown, "an http URL must be rejected");
    }
}

[TestClass]
public class FailureArtifactLogicTests
{
    [TestMethod]
    public void Slug_KeepsTheFirstLineAsFileNameSafeText()
    {
        Assert.AreEqual("expect-page-toHaveTitle-Example-failed", FailureCapture.Slug("expect(page).toHaveTitle(\"Example\") failed\nline two"));
        Assert.AreEqual("assertion", FailureCapture.Slug("!!!"));
        Assert.IsTrue(FailureCapture.Slug(new string('a', 300)).Length <= 60);
    }

    [TestMethod]
    public void Attachments_AreEmptyUntilAFileIsSaved()
    {
        var failure = new AssertionException("boom");

        Assert.AreEqual(0, failure.Attachments.Count);
        Assert.IsNull(Assertions.FailureArtifacts, "artifacts are off unless a caller sets them");
    }

    [TestMethod]
    public void Defaults_SaveEveryKindOfArtifact()
    {
        var options = new FailureArtifactOptions();

        Assert.IsTrue(options.Screenshot);
        Assert.IsTrue(options.Trace);
        Assert.IsTrue(options.Har);
        Assert.AreEqual("webwright-failures", options.Directory);
    }
}
