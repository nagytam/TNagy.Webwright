using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class SubresourceIntegrityBrowserTests : BrowserTestBase
{
    private const string Hash = "sha384-oqVuAfXRKap7fdgcCY5uykM6+R9GqQ8K/uxy9rx7HNQlGYl1kPzQho1wx4JwY8wC";

    [TestMethod]
    public async Task ThirdPartyScriptWithoutIntegrity_IsFlagged()
    {
        Server.Route("/sri", $"""
            <!doctype html><body>
            <script src="{Server.CrossSiteUrl("/lib.js")}"></script>
            </body>
            """);
        await Page.GotoAsync(Server.Url("/sri"));

        var report = await Page.Security.SubresourceIntegrityAsync();

        Assert.IsTrue(report.Violations.Any(v => v.Rule == SubresourceIntegrityRule.MissingIntegrity && v.Url.Contains("/lib.js")), report.ToString());
    }

    [TestMethod]
    public async Task ThirdPartyStylesheetWithIntegrityAndCrossorigin_Passes()
    {
        Server.Route("/sri-ok", $"""
            <!doctype html><head>
            <link rel="stylesheet" href="{Server.CrossSiteUrl("/theme.css")}" integrity="{Hash}" crossorigin="anonymous">
            </head><body>ok</body>
            """);
        await Page.GotoAsync(Server.Url("/sri-ok"));

        var report = await Page.Security.SubresourceIntegrityAsync();

        Assert.IsTrue(report.Passed, report.ToString());
        Assert.AreEqual(1, report.ElementsChecked);
    }

    [TestMethod]
    public async Task IntegrityWithoutCrossorigin_IsFlagged()
    {
        Server.Route("/sri-co", $"""
            <!doctype html><body>
            <script src="{Server.CrossSiteUrl("/lib2.js")}" integrity="{Hash}"></script>
            </body>
            """);
        await Page.GotoAsync(Server.Url("/sri-co"));

        var report = await Page.Security.SubresourceIntegrityAsync();

        Assert.IsTrue(report.Violations.Any(v => v.Rule == SubresourceIntegrityRule.IntegrityWithoutCrossorigin), report.ToString());
    }
}

[TestClass]
public class StorageBrowserTests : BrowserTestBase
{
    [TestMethod]
    public async Task PersonalDataInLocalStorage_IsFlagged_AndTheValueIsNotReported()
    {
        Server.Route("/storage", "<!doctype html><body>storage</body>");
        await Page.GotoAsync(Server.Url("/storage"));
        await Page.EvaluateAsync("localStorage.setItem('profile', 'jane.doe@example.com')");
        await Page.EvaluateAsync("sessionStorage.setItem('password', 'hunter2')");

        var report = await Page.Security.StorageAsync();

        Assert.IsTrue(report.Violations.Any(v => v.Rule == StorageRule.EmailAddress && v.Area == "local" && v.Key == "profile"), report.ToString());
        Assert.IsTrue(report.Violations.Any(v => v.Rule == StorageRule.SensitiveKeyName && v.Area == "session" && v.Key == "password"), report.ToString());
        Assert.IsFalse(report.ToString().Contains("jane.doe", StringComparison.Ordinal));
        Assert.IsFalse(report.ToString().Contains("hunter2", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task EmptyStorage_Passes()
    {
        Server.Route("/empty", "<!doctype html><body>empty</body>");
        await Page.GotoAsync(Server.Url("/empty"));
        await Page.EvaluateAsync("localStorage.clear(); sessionStorage.clear()");

        var report = await Page.Security.StorageAsync();

        Assert.IsTrue(report.Passed, report.ToString());
        Assert.AreEqual(0, report.EntriesChecked);
    }
}
