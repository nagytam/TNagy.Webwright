using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TNagy.Webwright.MSTest;

/// <summary>Base class giving each test a new page.</summary>
/// <example>
/// <code>
/// [TestClass]
/// public sealed class HomeTests : PageTest
/// {
///     [TestMethod]
///     public async Task HasATitle()
///     {
///         await Page.GotoAsync("https://example.com");
///         await Expect(Page).ToHaveTitleAsync("Example Domain");
///     }
/// }
/// </code>
/// </example>
public abstract class PageTest : ContextTest
{
    public Page Page { get; private set; } = null!;

    [TestInitialize]
    public async Task InitializePageAsync() => Page = await Context.NewPageAsync().ConfigureAwait(false);

    public static LocatorAssertions Expect(Locator locator) => Assertions.Expect(locator);

    public static PageAssertions Expect(Page page) => Assertions.Expect(page);

    public static LocatorAssertions Expect(ILocator locator) => Assertions.Expect(locator);

    public static PageAssertions Expect(IPage page) => Assertions.Expect(page);
}
