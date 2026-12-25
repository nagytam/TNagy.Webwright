using System.Text.Json;
using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class CompatibilityOverloadTests : BrowserTestBase
{
    [TestMethod]
    public async Task GetByRole_AcceptsAnAriaRole()
    {
        await Page.SetContentAsync("<button>Save</button><a href='#'>Home</a>");

        Assert.AreEqual(1, await Page.GetByRole(AriaRole.Button).CountAsync());
        Assert.AreEqual(1, await Page.GetByRole(AriaRole.Link).CountAsync());
        Assert.AreEqual(1, await Page.Locator("body").GetByRole(AriaRole.Link).CountAsync());
    }

    [TestMethod]
    public async Task GetByLabel_AcceptsOptions()
    {
        await Page.SetContentAsync("<label>Full name <input></label><label>Name <input></label>");

        Assert.AreEqual(2, await Page.GetByLabel("name").CountAsync());
        Assert.AreEqual(1, await Page.GetByLabel("Name", new GetByLabelOptions { Exact = true }).CountAsync());
    }

    [TestMethod]
    public async Task InterfaceLocator_HasTheLocatorAlias()
    {
        await Page.SetContentAsync("<div class='card'><button>Open</button></div>");

        ILocator card = Page.Locator(".card");
        Assert.AreEqual(1, await card.Locator("button").CountAsync());
    }

    [TestMethod]
    public async Task EvaluateAsync_WithoutTypeArgument_ReturnsJson()
    {
        var value = await Page.EvaluateAsync("1 + 1");

        Assert.IsNotNull(value);
        Assert.AreEqual(2, value.Value.GetInt32());
    }

    [TestMethod]
    public async Task Assertions_AcceptAnOptionsObject()
    {
        await Page.SetContentAsync("<p>Ready</p>");

        await Expect(Page.Locator("p")).ToHaveTextAsync("Ready", new AssertionOptions { Timeout = 2_000 });
        await Expect(Page.Locator("p")).ToHaveTextAsync("Ready", (AssertionOptions?)null);
        await Expect(Page.Locator("p")).Not.ToHaveTextAsync("Other", new AssertionOptions { Timeout = 2_000 });
    }
}
