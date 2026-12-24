using System.Text;
using TNagy.Webwright.Ai;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Inspectors, audits, the recorder and the built-in model wrapper.</summary>
[TestClass]
public class InspectorTests : BrowserTestBase
{
    private async Task<string> ServeStyledPageAsync()
    {
        Server.Route("/styles.css", "p { color: red } .unused { color: blue }", "text/css");
        Server.Route("/styled", "<!doctype html><link rel=stylesheet href='/styles.css'><p>text</p>");
        await Page.GotoAsync(Server.Url("/styled"));
        return Server.Url("/styles.css");
    }

    [TestMethod]
    public async Task CssCoverage_KnowsStylesheets_AfterTheInspectorWasUsed()
    {
        var sheet = await ServeStyledPageAsync();
        await Page.Css.MatchedRulesAsync(Page.Locator("p"));

        await Page.Coverage.StartAsync(javaScript: false);
        var report = await Page.Coverage.StopAsync();

        Assert.IsTrue(report.Css.Any(c => c.StyleSheetUrl == sheet), string.Join(", ", report.Css.Select(c => c.StyleSheetUrl)));
    }

    [TestMethod]
    public async Task CssInspector_KnowsStylesheets_AfterCoverageWasUsed()
    {
        var sheet = await ServeStyledPageAsync();
        await Page.Coverage.StartAsync(javaScript: false);
        await Page.Coverage.StopAsync();

        var rules = await Page.Css.MatchedRulesAsync(Page.Locator("p"));

        Assert.IsTrue(rules.Any(r => r.StyleSheetUrl == sheet), string.Join(", ", rules.Select(r => r.StyleSheetUrl)));
    }

    [TestMethod]
    public async Task AccessibilityAudit_DoesNotKeepElementsAlive()
    {
        await SetHtmlAsync("<div id=list><button></button></div>");
        await Page.EvaluateAsync<int>("(window.weak = new WeakRef(list.firstChild), 0)");

        var report = await Page.Accessibility.AuditAsync();
        Assert.IsTrue(report.Violations.Any(v => v.Rule == AccessibilityRule.MissingName));
        await Page.EvaluateAsync<int>("(list.replaceChildren(), 0)");
        await Page.EvaluateAsync<int>("0");
        await Page.HeapProfiler.CollectGarbageAsync();

        Assert.IsTrue(await Page.EvaluateAsync<bool>("weak.deref() === undefined"), "the removed element is still referenced");
    }

    [TestMethod]
    public async Task Recording_CanStart_AfterACancelledAttempt()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => Context.StartRecordingAsync(cancelled.Token));

        var recorder = await Context.StartRecordingAsync();

        StringAssert.Contains(await recorder.StopAsync(), "Playwright.CreateAsync");
    }

    // Stands in for the model, which is a download of several gigabytes.
    private const string FakeModel = """
        window.destroyed = 0;
        window.LanguageModel = {
          availability: async () => 'available',
          create: async function make() {
            return { inputUsage: 1, inputQuota: 100, prompt: async (text) => 'echo: ' + text,
                     clone: () => make(), destroy: () => window.destroyed++ };
          },
        };
        """;

    [TestMethod]
    public async Task ModelSession_IsDestroyedWhenDisposed()
    {
        await Page.EvaluateAsync<int>($"(() => {{ {FakeModel} return 0; }})()");
        var model = new ChromeBuiltInModel(Page);

        await using (var session = await model.CreateSessionAsync())
        {
            Assert.AreEqual("echo: hi", await session.PromptAsync("hi"));
        }

        Assert.AreEqual(1, await Page.EvaluateAsync<int>("destroyed"));
    }

    [TestMethod]
    public async Task ModelSession_CanBeDisposed_AfterItsPageClosed()
    {
        await Page.EvaluateAsync<int>($"(() => {{ {FakeModel} return 0; }})()");
        var session = await new ChromeBuiltInModel(Page).CreateSessionAsync();
        await Page.CloseAsync();

        await session.DisposeAsync();

        await Assert.ThrowsAsync<WebwrightException>(() => session.PromptAsync("hi"));
    }

    [TestMethod]
    public void SummarizeSnapshot_RejectsOtherJson()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "[1, 2]", new UTF8Encoding(false));

            Assert.ThrowsExactly<WebwrightException>(() => HeapProfiler.SummarizeSnapshot(file));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
