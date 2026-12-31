using System.Text.RegularExpressions;
using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class PageErrorAssertionTests : BrowserTestBase
{
    private const double ShortTimeout = 500;

    [TestMethod]
    public async Task NoConsoleErrors_PassesOnACleanPage()
    {
        await SetHtmlAsync("<p>clean</p>");
        await Page.ClearConsoleMessagesAsync();
        await Expect(Page).ToHaveNoConsoleErrorsAsync();
        await Expect(Page).Not.ToHaveConsoleMessageAsync("never logged");
    }

    [TestMethod]
    public async Task NoConsoleErrors_FailsOnAnErrorAndNamesIt()
    {
        await SetHtmlAsync("<p>errors</p>");
        await Page.ClearConsoleMessagesAsync();
        await Page.EvaluateAsync<object>("console.error('console boom')");

        var failure = await Assert.ThrowsAsync<AssertionException>(() => Expect(Page).ToHaveNoConsoleErrorsAsync(timeout: ShortTimeout));
        StringAssert.Contains(failure.Message, "console boom");

        await Expect(Page).Not.ToHaveNoConsoleErrorsAsync();
        await Expect(Page).ToHaveNoConsoleErrorsAsync(ignore: new Regex("console boom"));
    }

    [TestMethod]
    public async Task ConsoleMessage_MatchesTextAndType()
    {
        await SetHtmlAsync("<p>messages</p>");
        await Page.ClearConsoleMessagesAsync();
        await Page.EvaluateAsync<object>("console.warn('careful now')");

        await Expect(Page).ToHaveConsoleMessageAsync("careful now", "warning");
        await Expect(Page).ToHaveConsoleMessageAsync(new Regex("^careful"));
        await Expect(Page).Not.ToHaveConsoleMessageAsync("careful now", "error", ShortTimeout);
        await Expect(Page).ToHaveNoConsoleErrorsAsync();
    }

    [TestMethod]
    public async Task PageErrors_AreAssertedByMessageAndIgnorable()
    {
        await SetHtmlAsync("<p>page errors</p>");
        await Page.ClearPageErrorsAsync();
        await Expect(Page).ToHaveNoPageErrorsAsync();

        await Page.EvaluateAsync<object>("setTimeout(() => { throw new Error('page boom') })");

        await Expect(Page).ToHavePageErrorAsync(new Regex("page boom"));
        await Expect(Page).Not.ToHaveNoPageErrorsAsync();
        await Expect(Page).ToHaveNoPageErrorsAsync(ignore: new Regex("page boom"));
        var failure = await Assert.ThrowsAsync<AssertionException>(() => Expect(Page).ToHaveNoPageErrorsAsync(timeout: ShortTimeout));
        StringAssert.Contains(failure.Message, "page boom");
    }

    [TestMethod]
    public async Task FailedRequests_AreReportedAndIgnorable()
    {
        await SetHtmlAsync("<p>requests</p>");
        await Page.RouteAsync(new Regex("/assert-blocked$"), r => r.AbortAsync("blockedbyclient"));
        await Page.EvaluateAsync<object>("fetch('" + Server.Url("/assert-blocked") + "').catch(() => {})");

        await Expect(Page).Not.ToHaveNoFailedRequestsAsync();
        await Expect(Page).ToHaveNoFailedRequestsAsync(ignore: new Regex("assert-blocked"));
    }

    [TestMethod]
    public async Task HttpErrors_AreReportedAndIgnorable()
    {
        // A cross-origin fetch of a 404 fails without a response, so the page must be on the server's origin.
        Server.Route("/assert-gone", "gone", status: 404);
        Server.Route("/assert-host", "<p>http</p>");
        // The browser also asks for a favicon, and an unrouted one would be a second, unrelated HTTP error.
        Server.Route("/favicon.ico", string.Empty, "image/x-icon");
        await Page.GotoAsync(Server.Url("/assert-host"));
        await Page.EvaluateAsync<object>("fetch('" + Server.Url("/assert-gone") + "').catch(() => {})");

        await Expect(Page).Not.ToHaveNoHttpErrorsAsync();
        await Expect(Page).ToHaveNoHttpErrorsAsync(ignore: new Regex("assert-gone"));
    }
}
