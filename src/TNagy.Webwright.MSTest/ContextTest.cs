using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TNagy.Webwright.MSTest;

/// <summary>
/// Base class giving each test its own browser context. When a test does not pass, a screenshot of every page and,
/// with <see cref="TraceOnFailure"/>, a trace are attached to its results.
/// </summary>
public abstract class ContextTest : BrowserTest
{
    public BrowserContext Context { get; private set; } = null!;

    protected virtual BrowserNewContextOptions ContextOptions => new();

    /// <summary>
    /// Record every test and keep the recording of those that fail. A trace holds page content and request headers:
    /// see <see cref="ContextTracing"/> before publishing test results.
    /// </summary>
    protected virtual bool TraceOnFailure => true;

    [TestInitialize]
    public async Task InitializeContextAsync()
    {
        Context = await Browser.NewContextAsync(ContextOptions).ConfigureAwait(false);

        // Otherwise the test only sees a failed request.
        Context.RouteHandlerFailed += failure =>
            TestContext.WriteLine($"The route handler for {failure.Request.Url} failed: {failure.Exception}");
        if (TraceOnFailure)
        {
            await Context.Tracing.StartAsync(new ContextTracingOptions { Title = TestContext.TestName }).ConfigureAwait(false);
        }
    }

    [TestCleanup]
    public async Task CleanupContextAsync()
    {
        if (Context is null)
        {
            return;
        }

        try
        {
            var failed = TestContext.CurrentTestOutcome is not (UnitTestOutcome.Passed or UnitTestOutcome.Inconclusive);
            if (failed)
            {
                await SaveScreenshotsAsync().ConfigureAwait(false);
            }

            if (Context.Tracing.IsRecording)
            {
                var path = failed ? ResultPath("trace.html") : null;
                await Context.Tracing.StopAsync(path).ConfigureAwait(false);
                if (path is not null)
                {
                    TestContext.AddResultFile(path);
                }
            }
        }
        finally
        {
            await Context.CloseAsync().ConfigureAwait(false);
        }
    }

    private async Task SaveScreenshotsAsync()
    {
        var index = 0;
        foreach (var page in Context.Pages)
        {
            var path = ResultPath($"page{++index}.png");
            try
            {
                await page.ScreenshotAsync(new ScreenshotOptions { Path = path, Timeout = 5_000 }).ConfigureAwait(false);
                TestContext.AddResultFile(path);
            }
            catch (WebwrightException ex)
            {
                // A crashed or blocked page must not hide the test's own failure.
                TestContext.WriteLine($"No screenshot of {page.Url}: {ex.Message}");
            }
        }
    }

    private string ResultPath(string suffix)
    {
        var name = string.Concat((TestContext.TestName ?? "test").Split(Path.GetInvalidFileNameChars()));
        var directory = TestContext.TestResultsDirectory ?? Path.Combine(Path.GetTempPath(), "webwright-results");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, $"{(name.Length > 60 ? name[..60] : name)}-{Guid.NewGuid().ToString("N")[..8]}-{suffix}");
    }
}
