using TNagy.Webwright.Ai;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
[Ignore("On-device AI model tests are very time intensive; disabled for now.")]
public class BuiltInAiSessionTests : BrowserTestBase
{
    private ChromeBuiltInModel _model = null!;

    [TestInitialize]
    public async Task Load()
    {
        // The Prompt API needs a served secure origin, not about:blank.
        Server.Route("/ai", "<!doctype html><title>ai</title>");
        await Page.GotoAsync(Server.Url("/ai"));
        _model = new ChromeBuiltInModel(Page);
    }

    [TestMethod]
    public async Task CreateSession_RefusesToDownloadUnlessAllowed()
    {
        var state = await _model.AvailabilityAsync();
        if (state != "downloadable")
        {
            Assert.Inconclusive($"This test needs the model to be 'downloadable' (it is '{state}').");
        }

        var ex = await Assert.ThrowsAsync<WebwrightException>(() => _model.CreateSessionAsync());
        StringAssert.Contains(ex.Message, "downloadable");
        StringAssert.Contains(ex.Message, "AllowDownload");
    }

    [TestMethod]
    public async Task Session_KeepsContextAcrossPromptsAndReportsUsage()
    {
        var state = await _model.AvailabilityAsync();
        if (state != "available")
        {
            Assert.Inconclusive($"The built-in model is '{state}'; sessions run only when it is 'available'.");
        }

        var session = await _model.CreateSessionAsync(new ChromeModelSessionOptions { SystemPrompt = "Answer with one word." });
        try
        {
            Assert.IsTrue(session.InputQuota > 0);
            var reply = await session.PromptAsync("Say hello.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(reply));

            await session.UsageAsync();
            Assert.IsTrue(session.InputUsage > 0, "the prompt should have used some context");
            Assert.IsTrue(session.InputUsage <= session.InputQuota);
        }
        finally
        {
            await session.DestroyAsync();
        }
    }

    [TestMethod]
    public async Task Clone_CopiesTheSessionIntoAnIndependentOne()
    {
        var state = await _model.AvailabilityAsync();
        if (state != "available")
        {
            Assert.Inconclusive($"The built-in model is '{state}'; cloning needs it 'available'.");
        }

        var original = await _model.CreateSessionAsync();
        var copy = await original.CloneAsync();
        try
        {
            Assert.AreNotEqual(original.Id, copy.Id);
            Assert.IsFalse(string.IsNullOrWhiteSpace(await copy.PromptAsync("Say hi.")));
        }
        finally
        {
            await copy.DestroyAsync();
            await original.DestroyAsync();
        }
    }

    [TestMethod]
    public async Task Destroyed_SessionRejectsPrompts_AndDestroyIsIdempotent()
    {
        var state = await _model.AvailabilityAsync();
        if (state != "available")
        {
            Assert.Inconclusive($"The built-in model is '{state}'; this test needs it 'available'.");
        }

        var session = await _model.CreateSessionAsync();
        await session.DestroyAsync();
        await session.DestroyAsync();

        await Assert.ThrowsAsync<WebwrightException>(() => session.PromptAsync("still there?"));
    }

    [TestMethod]
    public async Task Download_ReturnsAtOnceWhenTheModelIsAlreadyAvailable()
    {
        var state = await _model.AvailabilityAsync();
        if (state != "available")
        {
            Assert.Inconclusive($"The built-in model is '{state}'; a full download is not run in tests.");
        }

        double reported = -1;
        await _model.DownloadAsync(p => reported = p);
        Assert.AreEqual(1, reported, 0.0001);
    }

    [TestMethod]
    [Timeout(60 * 60_000)] // Overrides the suite limit: this downloads gigabytes.
    public async Task Download_ReportsProgressWhileTheModelIsDownloaded()
    {
        // This downloads several gigabytes, so it runs only when explicitly requested.
        if (Environment.GetEnvironmentVariable("WEBWRIGHT_ALLOW_MODEL_DOWNLOAD") != "1")
        {
            Assert.Inconclusive("Set WEBWRIGHT_ALLOW_MODEL_DOWNLOAD=1 to run the multi-gigabyte model download.");
        }

        var state = await _model.AvailabilityAsync();
        if (state != "downloadable")
        {
            Assert.Inconclusive($"Progress is reported only while the model downloads; it is '{state}' here.");
        }

        var reports = new List<double>();
        await _model.DownloadAsync(reports.Add);
        Assert.IsTrue(reports.Count > 0);
        Assert.AreEqual(1, reports[^1], 0.0001);
    }
}
