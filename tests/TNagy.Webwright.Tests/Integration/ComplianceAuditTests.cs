using System.Text;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class PrivacyAuditTests : BrowserTestBase
{
    private string Pixel(string path) => Server.CrossSiteUrl(path);

    [TestMethod]
    public async Task NonEssentialCookiesAndTrackersBeforeConsent_AreViolations()
    {
        Server.Route("/consent", $"""
            <!doctype html><body>
            <script>document.cookie = "_ga=1; path=/";</script>
            <img src="{Pixel("/pixel.gif")}" width="1" height="1">
            <button id="accept" onclick="document.cookie = 'consent=yes; path=/'">Accept</button>
            </body>
            """, setCookie: "session=abc; Path=/");
        Server.Route("/pixel.gif", "GIF89a", "image/gif");

        await Page.Privacy.StartAsync(new PrivacyAuditOptions { EssentialCookies = ["session"] });
        await Page.GotoAsync(Server.Url("/consent"));
        await Page.Privacy.ConsentGivenAsync(ConsentChoice.Accepted);
        await Page.Locator("#accept").ClickAsync();

        var report = await Page.Privacy.ReportAsync();

        var violations = report.Violations.Select(v => $"{v.Rule} {v.Subject}").ToArray();
        CollectionAssert.Contains(violations, "NonEssentialCookieBeforeConsent _ga", report.ToString());
        Assert.IsTrue(
            report.Violations.Any(v => v.Rule == PrivacyRule.ThirdPartyRequestBeforeConsent && v.Subject.EndsWith("/pixel.gif")),
            report.ToString());
        CollectionAssert.DoesNotContain(violations, "NonEssentialCookieBeforeConsent session", "an essential cookie is allowed");
        Assert.IsFalse(report.Violations.Any(v => v.Subject == "consent"), "cookies set after accepting are allowed");
        Assert.IsTrue(report.Cookies.Single(c => c.Name == "session").Essential);
    }

    [TestMethod]
    public async Task EssentialCookiesAndAllowedThirdParties_Pass()
    {
        Server.Route("/clean", $"""
            <!doctype html><body><img src="{Pixel("/cdn.gif")}" width="1" height="1"><h1>Clean</h1></body>
            """, setCookie: "session=abc; Path=/");
        Server.Route("/cdn.gif", "GIF89a", "image/gif");

        await Page.Privacy.StartAsync(new PrivacyAuditOptions
        {
            EssentialCookies = ["sess*"],
            AllowedThirdParties = ["127.0.0.1"],
        });
        await Page.GotoAsync(Server.Url("/clean"));

        var report = await Page.Privacy.ReportAsync();

        Assert.IsTrue(report.Passed, report.ToString());
        Assert.IsTrue(report.ThirdPartyRequests.Single().Allowed);
    }

    [TestMethod]
    public async Task ActivityAfterRejection_IsAViolation()
    {
        Server.Route("/reject", $"""
            <!doctype html><body>
            <button id="reject" onclick="document.cookie = 'ads=1; path=/'; new Image().src = '{Pixel("/track.gif")}'">Reject</button>
            </body>
            """);
        Server.Route("/track.gif", "GIF89a", "image/gif");

        await Page.Privacy.StartAsync();
        await Page.GotoAsync(Server.Url("/reject"));
        await Page.Privacy.ConsentGivenAsync(ConsentChoice.Rejected);
        await Page.Locator("#reject").ClickAsync();
        await Page.WaitForFunctionAsync("performance.getEntriesByType('resource').some(e => e.name.includes('track.gif'))");

        var report = await Page.Privacy.ReportAsync();

        CollectionAssert.Contains(
            report.Violations.Select(v => v.Rule).ToArray(),
            PrivacyRule.NonEssentialCookieAfterRejection,
            report.ToString());
        CollectionAssert.Contains(
            report.Violations.Select(v => v.Rule).ToArray(),
            PrivacyRule.ThirdPartyRequestAfterRejection,
            report.ToString());
    }

    [TestMethod]
    public async Task ReportBeforeStart_Throws()
    {
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Page.Privacy.ReportAsync());
    }
}

[TestClass]
public class SecurityHeaderBrowserTests : BrowserTestBase
{
    [TestMethod]
    public async Task CheckHeadersAsync_ReadsTheResponseOfAPage()
    {
        Server.Handle("/headers", context =>
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.AddHeader("X-Content-Type-Options", "nosniff");
            context.Response.AddHeader("X-Powered-By", "Express");
            var body = Encoding.UTF8.GetBytes("<!doctype html><title>Headers</title>");
            context.Response.OutputStream.Write(body, 0, body.Length);
        });

        var response = await Page.GotoAsync(Server.Url("/headers"));
        var report = await Page.Security.CheckHeadersAsync(response!);

        // The test server's own Server header names its version, so it is reported too; it is not asserted here.
        var found = report.Findings.Select(f => f.Header).ToArray();
        foreach (var expected in new[] { "Content-Security-Policy", "X-Frame-Options", "Referrer-Policy", "X-Powered-By" })
        {
            CollectionAssert.Contains(found, expected, report.ToString());
        }

        CollectionAssert.DoesNotContain(found, "X-Content-Type-Options", report.ToString());
    }
}
