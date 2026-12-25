using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Custom selector engines registered with Selectors.RegisterAsync. Names are unique per test because the
/// browser, and so its selector registry, is shared by the test run.</summary>
[TestClass]
public class SelectorEngineTests : BrowserTestBase
{
    private const string DataFlag = """
    {
      queryAll(root, selector) {
        return Array.from(root.querySelectorAll('[data-flag]')).filter((el) => el.dataset.flag === selector);
      }
    }
    """;

    [TestMethod]
    public async Task RegisteredEngine_FindsElementsByBody()
    {
        await Browser.Selectors.RegisterAsync("flag-a", new SelectorsRegisterOptions { Script = DataFlag });
        await SetHtmlAsync("<button data-flag='on'>On</button><button data-flag='off'>Off</button>");

        Assert.AreEqual("On", await Page.Locator("flag-a=on").TextContentAsync());
        Assert.AreEqual("Off", await Page.Locator("flag-a=off").TextContentAsync());
    }

    [TestMethod]
    public async Task RegisteredEngine_ChainsWithOtherSelectors()
    {
        await Browser.Selectors.RegisterAsync("flag-b", new SelectorsRegisterOptions { Script = DataFlag });
        await SetHtmlAsync("<div id='a'><b data-flag='on'>one</b></div><div id='b'><b data-flag='on'>two</b></div>");

        Assert.AreEqual("two", await Page.Locator("#b >> flag-b=on").TextContentAsync());
        Assert.AreEqual(2, await Page.Locator("flag-b=on").CountAsync());
    }

    [TestMethod]
    public async Task RegisteredEngine_ObjectWithOnlyQuery_IsUsed()
    {
        const string single = "{ query(root, selector) { return root.querySelector('[data-single=' + selector + ']'); } }";
        await Browser.Selectors.RegisterAsync("single-c", new SelectorsRegisterOptions { Script = single });
        await SetHtmlAsync("<p data-single='x'>hit</p>");

        Assert.AreEqual("hit", await Page.Locator("single-c=x").TextContentAsync());
    }

    [TestMethod]
    public async Task RegisteredEngine_WorksWithGetByRoleChain()
    {
        await Browser.Selectors.RegisterAsync("flag-d", new SelectorsRegisterOptions { Script = DataFlag });
        await SetHtmlAsync("<section><button data-flag='go'>Go</button></section>");

        await Page.Locator("section").Locator("flag-d=go").ClickAsync();
    }

    [TestMethod]
    public async Task EngineFromFile_IsLoaded()
    {
        var path = Path.Combine(Path.GetTempPath(), $"webwright-engine-{Guid.NewGuid():N}.js");
        await File.WriteAllTextAsync(path, DataFlag);
        try
        {
            await Browser.Selectors.RegisterAsync("flag-e", new SelectorsRegisterOptions { Path = path });
            await SetHtmlAsync("<i data-flag='f'>file</i>");

            Assert.AreEqual("file", await Page.Locator("flag-e=f").TextContentAsync());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task InvalidRegistrations_Throw()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Browser.Selectors.RegisterAsync("css", new SelectorsRegisterOptions { Script = DataFlag }));
        await Assert.ThrowsAsync<ArgumentException>(() => Browser.Selectors.RegisterAsync("bad name", new SelectorsRegisterOptions { Script = DataFlag }));
        await Assert.ThrowsAsync<ArgumentException>(() => Browser.Selectors.RegisterAsync("flag-f", new SelectorsRegisterOptions()));
    }

    [TestMethod]
    public async Task UnregisteredPrefix_StaysCss()
    {
        await SetHtmlAsync("<a href='x' data-nope='1'>css</a>");

        Assert.AreEqual("css", await Page.Locator("a[href=x]").TextContentAsync());
    }
}
