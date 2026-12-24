using TNagy.Webwright.Internal;
using TNagy.Webwright.MSTest;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class MSTestHelperTests : PageTest
{
    [TestInitialize]
    public async Task SkipWithoutBrowserAsync()
    {
        // The base class has already launched; this is for the message when it could not.
        Assert.IsNotNull(await SharedBrowser.GetBrowserAsync());
    }

    [TestMethod]
    public async Task PageTestGivesAWorkingPage()
    {
        await Page.SetContentAsync("<title>helper</title><button>Go</button>");
        await Expect(Page).ToHaveTitleAsync("helper");
        await Expect(Page.GetByRole("button")).ToHaveTextAsync("Go");
        Assert.AreSame(Context, Page.Context);
        Assert.AreSame(Browser, Context.Browser);
        Assert.IsTrue(Context.Tracing.IsRecording);
    }

    [TestMethod]
    public async Task TestsOfAClassShareABrowser()
    {
        var first = Browser;
        await InitializeBrowserAsync();
        Assert.AreSame(first, Browser);
    }

    [TestMethod]
    public async Task FailedTestsKeepAScreenshotAndATrace()
    {
        var context = new RecordingContext(TestContext);
        var test = new FailingTest { TestContext = context };
        await test.InitializeBrowserAsync();
        await test.InitializeContextAsync();
        await test.InitializePageAsync();
        await test.Page.SetContentAsync("<p>broken</p>");
        await test.CleanupContextAsync();

        Assert.AreEqual(2, context.Files.Count);
        Assert.IsTrue(context.Files.Any(f => f.EndsWith("page1.png", StringComparison.Ordinal) && new FileInfo(f).Length > 0));
        var trace = context.Files.Single(f => f.EndsWith("trace.html", StringComparison.Ordinal));
        StringAssert.Contains(await File.ReadAllTextAsync(trace), "setContent");
        context.Files.ForEach(File.Delete);
        Assert.IsTrue(test.Page.IsClosed);
    }

    [TestMethod]
    public async Task DownloadChromeIfMissing_DoesNotReplaceTheRequestedChannel()
    {
        if (ChromeExecutable.EdgeCandidatePaths("msedge-canary").Any(File.Exists)
            || Environment.GetEnvironmentVariable(ChromeExecutable.EdgeEnvironmentVariable) is not null)
        {
            Assert.Inconclusive("Needs a channel that is not installed.");
        }

        var test = new MissingEdgeTest { TestContext = new RecordingContext(TestContext, "MissingEdge") };

        await Assert.ThrowsAsync<BrowserNotFoundException>(() => test.InitializeBrowserAsync());
    }

    private sealed class MissingEdgeTest : BrowserTest
    {
        protected override BrowserTypeLaunchOptions LaunchOptions => new() { Channel = "msedge-canary" };

        protected override bool DownloadChromeIfMissing => true;
    }

    private sealed class FailingTest : PageTest;

    private sealed class RecordingContext(TestContext inner, string? className = null) : TestContext
    {
        public List<string> Files { get; } = new();

        public override IDictionary<string, object?> Properties => className is null
            ? inner.Properties
            : new Dictionary<string, object?>(inner.Properties) { ["FullyQualifiedTestClassName"] = className };

        public override UnitTestOutcome CurrentTestOutcome => UnitTestOutcome.Failed;

        public override void AddResultFile(string fileName) => Files.Add(fileName);

        public override void Write(string? message) => inner.Write(message);

        public override void Write(string format, params object?[] args) => inner.Write(format, args);

        public override void WriteLine(string? message) => inner.WriteLine(message);

        public override void WriteLine(string format, params object?[] args) => inner.WriteLine(format, args);

        public override void DisplayMessage(MessageLevel messageLevel, string message) => inner.DisplayMessage(messageLevel, message);
    }
}
