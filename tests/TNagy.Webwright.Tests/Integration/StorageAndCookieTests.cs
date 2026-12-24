using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class WebStorageTests : BrowserTestBase
{
    [TestInitialize]
    public async Task Load()
    {
        Server.Route("/store", "<!doctype html><title>store</title>");
        await Page.GotoAsync(Server.Url("/store"));
    }

    [TestMethod]
    public async Task LocalStorage_SetGetRemove()
    {
        await Page.LocalStorage.SetItemAsync("theme", "dark");
        Assert.AreEqual("dark", await Page.LocalStorage.GetItemAsync("theme"));

        await Page.LocalStorage.RemoveItemAsync("theme");
        Assert.IsNull(await Page.LocalStorage.GetItemAsync("theme"));
    }

    [TestMethod]
    public async Task LocalStorage_PersistsAcrossNavigation()
    {
        await Page.LocalStorage.SetItemAsync("user", "ada");
        await Page.GotoAsync(Server.Url("/store?again"));
        Assert.AreEqual("ada", await Page.LocalStorage.GetItemAsync("user"));
    }

    [TestMethod]
    public async Task SessionStorage_IsSeparateFromLocalStorage()
    {
        await Page.SessionStorage.SetItemAsync("tab", "one");
        Assert.AreEqual("one", await Page.SessionStorage.GetItemAsync("tab"));
        Assert.IsNull(await Page.LocalStorage.GetItemAsync("tab"));
    }

    [TestMethod]
    public async Task Keys_AndDictionary_ListEveryEntry()
    {
        await Page.LocalStorage.ClearAsync();
        await Page.LocalStorage.SetItemAsync("a", "1");
        await Page.LocalStorage.SetItemAsync("b", "2");

        var keys = await Page.LocalStorage.KeysAsync();
        CollectionAssert.AreEquivalent(new[] { "a", "b" }, keys.ToList());

        var dictionary = await Page.LocalStorage.ToDictionaryAsync();
        Assert.AreEqual("2", dictionary["b"]);
    }

    [TestMethod]
    public async Task Clear_EmptiesTheStorage()
    {
        await Page.SessionStorage.SetItemAsync("x", "y");
        await Page.SessionStorage.ClearAsync();
        Assert.AreEqual(0, (await Page.SessionStorage.KeysAsync()).Count);
    }

    [TestMethod]
    public async Task Values_WithQuotesAndNewlines_RoundTrip()
    {
        const string tricky = "he said \"hi\"\nand 'bye' \\ ✓";
        await Page.LocalStorage.SetItemAsync("tricky", tricky);
        Assert.AreEqual(tricky, await Page.LocalStorage.GetItemAsync("tricky"));
    }

    [TestMethod]
    public async Task OnAboutBlank_StorageIsRefused()
    {
        var blank = await Context.NewPageAsync();
        await Assert.ThrowsAsync<EvaluationException>(() => blank.LocalStorage.KeysAsync());
    }
}

[TestClass]
public class CookieApiTests : BrowserTestBase
{
    [TestInitialize]
    public void Routes()
    {
        Server.Route("/set", "<!doctype html><title>set</title>", setCookie: "server=yes; Path=/");
        Server.Route("/page", "<!doctype html><title>page</title>");
    }

    [TestMethod]
    public async Task CookieSetByServer_IsVisibleThroughTheContext()
    {
        await Page.GotoAsync(Server.Url("/set"));
        var cookies = await Context.CookiesAsync();
        Assert.IsTrue(cookies.Any(c => c.Name == "server" && c.Value == "yes"));
    }

    [TestMethod]
    public async Task AddCookies_AreSentWithRequests()
    {
        await Page.GotoAsync(Server.Url("/page"));
        await Page.AddCookiesAsync(new[] { new Cookie { Name = "token", Value = "abc" } });

        Assert.AreEqual("token=abc", await Page.EvaluateAsync<string>("document.cookie"));
    }

    [TestMethod]
    public async Task PageCookies_FilterByUrl()
    {
        await Page.GotoAsync(Server.Url("/page"));
        await Page.AddCookiesAsync(new[] { new Cookie { Name = "here", Value = "1", Url = Server.Url("/") } });
        await Context.AddCookiesAsync(new[] { new Cookie { Name = "other", Value = "2", Url = "https://elsewhere.test/" } });

        var local = await Page.CookiesAsync(Server.Url("/"));
        Assert.IsTrue(local.Any(c => c.Name == "here"));
        Assert.IsFalse(local.Any(c => c.Name == "other"));
    }

    [TestMethod]
    public async Task ClearCookies_RemovesEverything()
    {
        await Page.GotoAsync(Server.Url("/page"));
        await Page.AddCookiesAsync(new[] { new Cookie { Name = "gone", Value = "soon" } });
        await Page.ClearCookiesAsync();
        Assert.AreEqual(0, (await Context.CookiesAsync()).Count);
    }
}

[TestClass]
public class CookieMatcherTests
{
    private static Cookie Cookie(string domain, string path = "/", bool? secure = null) =>
        new() { Name = "n", Value = "v", Domain = domain, Path = path, Secure = secure };

    [TestMethod]
    public void ExactHost_Matches()
    {
        Assert.IsTrue(CookieMatcher.Matches(Cookie("example.com"), new Uri("http://example.com/")));
    }

    [TestMethod]
    public void LeadingDot_MatchesSubdomains()
    {
        Assert.IsTrue(CookieMatcher.Matches(Cookie(".example.com"), new Uri("https://api.example.com/x")));
    }

    [TestMethod]
    public void OtherHost_DoesNotMatch()
    {
        Assert.IsFalse(CookieMatcher.Matches(Cookie("example.com"), new Uri("http://notexample.com/")));
    }

    [TestMethod]
    public void Path_MustBeAPrefixOfTheRequestPath()
    {
        Assert.IsTrue(CookieMatcher.Matches(Cookie("example.com", "/app"), new Uri("http://example.com/app/page")));
        Assert.IsFalse(CookieMatcher.Matches(Cookie("example.com", "/app"), new Uri("http://example.com/other")));
    }

    [TestMethod]
    public void SecureCookie_OnlyMatchesHttps()
    {
        Assert.IsFalse(CookieMatcher.Matches(Cookie("example.com", secure: true), new Uri("http://example.com/")));
        Assert.IsTrue(CookieMatcher.Matches(Cookie("example.com", secure: true), new Uri("https://example.com/")));
    }

    [TestMethod]
    public void CookieWithoutDomain_NeverMatches()
    {
        var cookie = new Cookie { Name = "n", Value = "v" };
        Assert.IsFalse(CookieMatcher.Matches(cookie, new Uri("http://example.com/")));
    }
}
