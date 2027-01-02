# MSTest helpers

## MSTest helpers

`TNagy.Webwright.MSTest` is a separate project with three base classes: `BrowserTest` (one browser per
test class), `ContextTest` (a context per test; on failure it attaches screenshots and a trace) and
`PageTest` (a page per test).

```csharp
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TNagy.Webwright.MSTest;

[TestClass]
public sealed class HomeTests : PageTest
{
    [TestMethod]
    public async Task HasATitle()
    {
        await Page.SetContentAsync("<title>Home</title>");
        await Expect(Page).ToHaveTitleAsync("Home");
    }
}
```

Override `LaunchOptions`, `ContextOptions`, `TraceOnFailure` (on by default) or
`DownloadChromeIfMissing` (off by default, Chrome only).

