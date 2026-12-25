using TNagy.Webwright.Samples;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>The examples shipped with the library must keep working.</summary>
[TestClass]
public class SampleTests : BrowserTestBase
{
    public static IEnumerable<object[]> Names => Examples.All.Keys.Select(name => new object[] { name });

    [TestMethod]
    [DynamicData(nameof(Names))]
    public async Task Example_Runs(string name)
    {
        var output = Directory.CreateTempSubdirectory("webwright-sample-");
        try
        {
            await using var playwright = await Playwright.CreateAsync();
            await Examples.All[name](playwright, Browser, output.FullName);
        }
        finally
        {
            output.Delete(recursive: true);
        }
    }
}
