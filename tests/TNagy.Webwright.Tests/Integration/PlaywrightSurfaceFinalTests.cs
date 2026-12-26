using System.Text;
using System.Text.RegularExpressions;
using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Playwright members that were missing from the surface: modifiers, wait states, dialog types, scroll mode,
/// credentials sent always, strict selectors, video frame rate, artifact directories, signal handling, and refs.</summary>
[TestClass]
public class PlaywrightSurfaceFinalTests : BrowserTestBase
{
    [TestMethod]
    public async Task KeyboardModifier_ReachesTheClickEvent()
    {
        await SetHtmlAsync("<button id='b' onclick=\"window.shift = event.shiftKey\">go</button>");

        await Page.ClickAsync("#b", new ClickOptions { Modifiers = new[] { KeyboardModifier.Shift } });

        Assert.IsTrue(await Page.EvaluateAsync<bool>("window.shift"));
    }

    [TestMethod]
    public void KeyboardModifier_MapsToTheLibraryFlags()
    {
        Assert.AreEqual(KeyModifiers.Alt | KeyModifiers.Shift, ((ModifierKeys)new[] { KeyboardModifier.Alt, KeyboardModifier.Shift }).Value);
        Assert.AreEqual(KeyModifiers.Meta, ((ModifierKeys)KeyboardModifier.Meta).Value);
        Assert.AreEqual(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control, ((ModifierKeys)KeyboardModifier.ControlOrMeta).Value);
        Assert.AreEqual(KeyModifiers.Control, ((ModifierKeys)KeyModifiers.Control).Value);
    }

    [TestMethod]
    public async Task WaitForSelectorState_AcceptsThePlaywrightNames()
    {
        await SetHtmlAsync("<div id='host'></div>");
        await Page.EvaluateAsync<object>("setTimeout(() => document.getElementById('host').insertAdjacentHTML('beforeend', '<span id=late>x</span>'), 100)");

        await Page.WaitForSelectorAsync("#late", new WaitForOptions { State = WaitForSelectorState.Attached, Timeout = 5_000 });
        Assert.AreEqual(1, await Page.Locator("#late").CountAsync());

        await Page.WaitForSelectorAsync("#missing", new WaitForOptions { State = WaitForSelectorState.Hidden, Timeout = 2_000 });
        await Page.WaitForSelectorAsync("#missing", new WaitForOptions { State = WaitForState.Detached, Timeout = 2_000 });
    }

    [TestMethod]
    public void WaitForSelectorState_HasTheSameStatesAsWaitForState()
    {
        Assert.AreEqual(WaitForState.Attached, ((SelectorState)WaitForSelectorState.Attached).Value);
        Assert.AreEqual(WaitForState.Detached, ((SelectorState)WaitForSelectorState.Detached).Value);
        Assert.AreEqual(WaitForState.Visible, ((SelectorState)WaitForSelectorState.Visible).Value);
        Assert.AreEqual(WaitForState.Hidden, ((SelectorState)WaitForSelectorState.Hidden).Value);
    }

    [TestMethod]
    public async Task DialogType_MatchesWhatTheDialogReports()
    {
        var seen = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Dialog += async (_, dialog) =>
        {
            try
            {
                await dialog.AcceptAsync();
                seen.TrySetResult(dialog.Type);
            }
            catch (Exception ex)
            {
                seen.TrySetException(ex);
            }
        };
        await SetHtmlAsync("<p>dialog</p>");

        await Page.EvaluateAsync<object>("setTimeout(() => alert('hello'), 0)");

        Assert.AreEqual(DialogType.Alert, await seen.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.AreEqual("confirm", DialogType.Confirm);
        Assert.AreEqual("prompt", DialogType.Prompt);
        Assert.AreEqual("beforeunload", DialogType.BeforeUnload);
    }

    [TestMethod]
    public async Task ScrollMode_None_DoesNotScrollToTheElement()
    {
        await SetHtmlAsync("<div style='height:3000px'></div><button id='far' style='position:absolute;top:2500px' onclick=\"window.hit = true\">far</button>");

        await Assert.ThrowsAsync<TimeoutException>(() => Page.ClickAsync("#far", new ClickOptions { Scroll = ScrollMode.None, Timeout = 600 }));
        Assert.IsFalse(await Page.EvaluateAsync<bool>("!!window.hit"));

        await Page.ClickAsync("#far", new ClickOptions { Scroll = ScrollMode.Auto });
        Assert.IsTrue(await Page.EvaluateAsync<bool>("!!window.hit"));
    }

    [TestMethod]
    public async Task HttpCredentials_SendAlways_AddsTheHeaderBeforeTheChallenge()
    {
        const string path = "/surface-final/always";
        Server.Route(path, "<p>always</p>");
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes("user:secret"));
        var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            HttpCredentials = new HttpCredentials("user", "secret", Send: HttpCredentialsSend.Always),
        });
        try
        {
            var page = await context.NewPageAsync();
            await page.GotoAsync(Server.Url(path));
        }
        finally
        {
            await context.CloseAsync();
        }

        var record = Server.Requests.Last(r => r.Path == path);
        Assert.AreEqual("Basic " + credentials, record.Headers["Authorization"]);
    }

    [TestMethod]
    public async Task HttpCredentials_DefaultSend_DoesNotSendTheHeaderUnprompted()
    {
        const string path = "/surface-final/unprompted";
        Server.Route(path, "<p>plain</p>");
        var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            HttpCredentials = new HttpCredentials("user", "secret", Origin: Server.Url("/surface-final/other")[..^"/surface-final/other".Length]),
        });
        try
        {
            var page = await context.NewPageAsync();
            await page.GotoAsync(Server.Url(path));
        }
        finally
        {
            await context.CloseAsync();
        }

        Assert.IsFalse(Server.Requests.Last(r => r.Path == path).Headers.ContainsKey("Authorization"));
    }

    [TestMethod]
    public async Task ClientCertificates_ThrowsBecauseChromeCannotBeGivenOne()
    {
        await Assert.ThrowsAsync<NotSupportedException>(() => Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ClientCertificates = [new ClientCertificate { Origin = "https://example.com", CertPath = "cert.pem", KeyPath = "key.pem" }],
        }));
    }

    [TestMethod]
    public async Task RecordVideoFps_SetsTheFrameRateOfTheRecording()
    {
        var directory = Directory.CreateTempSubdirectory("webwright-fps-").FullName;
        try
        {
            var context = await Browser.NewContextAsync(new BrowserNewContextOptions { RecordVideoDir = directory, RecordVideoFps = 10 });
            var page = await context.NewPageAsync();
            await page.SetContentAsync("<p>frames</p>");
            var video = page.Video!;
            await context.CloseAsync();

            var bytes = await File.ReadAllBytesAsync(await video.PathAsync());
            Assert.AreEqual(100_000, BitConverter.ToInt32(bytes, 32), "microseconds per frame at 10 fps");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task RecordVideoFps_RejectsZero()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Browser.NewContextAsync(new BrowserNewContextOptions { RecordVideoFps = 0 }));
    }

    [TestMethod]
    public async Task StrictSelectors_DefaultFailsOnSeveralMatches_AndFalsePicksTheFirst()
    {
        await SetHtmlAsync("<button>one</button><button>two</button>");
        await Assert.ThrowsAsync<StrictModeViolationException>(() => Page.ClickAsync("button", new ClickOptions { Timeout = 1_000 }));

        var context = await Browser.NewContextAsync(new BrowserNewContextOptions { StrictSelectors = false });
        try
        {
            var page = await context.NewPageAsync();
            await page.SetContentAsync("<button onclick=\"window.clicked = 'first'\">one</button><button onclick=\"window.clicked = 'second'\">two</button>");

            await page.ClickAsync("button");
            Assert.AreEqual("first", await page.EvaluateAsync<string>("window.clicked"));

            // Locators stay strict in either mode.
            await Assert.ThrowsAsync<StrictModeViolationException>(() => page.Locator("button").ClickAsync(new ClickOptions { Timeout = 1_000 }));
        }
        finally
        {
            await context.CloseAsync();
        }
    }

    [TestMethod]
    public async Task GetByRef_ClicksTheElementOfTheLatestAiSnapshot()
    {
        await SetHtmlAsync("<main><button id='save' onclick=\"window.saved = true\">Save</button><a href='#'>Link</a></main>");

        var snapshot = await Page.AriaSnapshotAsync(AriaSnapshotMode.Ai);
        var match = Regex.Match(snapshot, "- button \"Save\" \\[ref=(e\\d+)\\]");
        Assert.IsTrue(match.Success, snapshot);

        await Page.GetByRef(match.Groups[1].Value).ClickAsync();

        Assert.IsTrue(await Page.EvaluateAsync<bool>("!!window.saved"));
        Assert.AreEqual(0, await Page.GetByRef("e99999").CountAsync());
    }

    [TestMethod]
    public async Task TracesDir_ResolvesARelativeTracePath()
    {
        var directory = Directory.CreateTempSubdirectory("webwright-traces-").FullName;
        var playwright = await Playwright.CreateAsync();
        var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true, TracesDir = directory });
        try
        {
            var context = await browser.NewContextAsync();
            await context.Tracing.StartAsync();
            var page = await context.NewPageAsync();
            await page.SetContentAsync("<p>trace</p>");
            await context.Tracing.StopAsync("nested/trace.html");

            Assert.IsTrue(File.Exists(Path.Combine(directory, "nested", "trace.html")));
        }
        finally
        {
            await browser.CloseAsync();
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task DownloadsPath_SavesDownloadsThereAndKeepsThemAfterTheContextCloses()
    {
        var directory = Directory.CreateTempSubdirectory("webwright-downloads-").FullName;
        Server.Handle("/surface-final/report", context =>
        {
            context.Response.ContentType = "application/octet-stream";
            context.Response.AddHeader("Content-Disposition", "attachment; filename=\"report.txt\"");
            context.Response.OutputStream.Write(Encoding.UTF8.GetBytes("kept"));
        });
        Server.Route("/surface-final/downloads-page", "<a href=/surface-final/report>get</a>");
        var playwright = await Playwright.CreateAsync();
        var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true, DownloadsPath = directory });
        string path;
        try
        {
            var context = await browser.NewContextAsync();
            var page = await context.NewPageAsync();
            await page.GotoAsync(Server.Url("/surface-final/downloads-page"));
            var download = await page.RunAndWaitForDownloadAsync(() => page.GetByText("get").ClickAsync());
            path = await download.PathAsync();
            await context.CloseAsync();
        }
        finally
        {
            await browser.CloseAsync();
        }

        try
        {
            Assert.AreEqual(directory, Path.GetDirectoryName(path));
            Assert.AreEqual("kept", await File.ReadAllTextAsync(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task HandleSignals_LaunchAndCloseWithEachHandlerOff()
    {
        var playwright = await Playwright.CreateAsync();
        var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            HandleSIGINT = false,
            HandleSIGTERM = false,
            HandleSIGHUP = false,
        });
        await browser.CloseAsync();
    }
}
