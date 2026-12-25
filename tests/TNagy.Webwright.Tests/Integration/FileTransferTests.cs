using System.Text;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class FileTransferTests : BrowserTestBase
{
    private const string Form = """
        <label for=one>Attachment</label><input id=one type=file>
        <input id=many type=file multiple>
        <input id=text>
        <script>
          window.events = [];
          for (const input of document.querySelectorAll('input[type=file]'))
            for (const type of ['input', 'change']) input.addEventListener(type, () => events.push(type));
          window.read = async (id) => (await Promise.all([...document.getElementById(id).files].map(async f => f.name + '=' + await f.text()))).join(';');
        </script>
        """;

    private string _directory = null!;

    [TestInitialize]
    public void CreateDirectory() => _directory = Directory.CreateTempSubdirectory("webwright-test-").FullName;

    [TestCleanup]
    public void DeleteDirectory() => Directory.Delete(_directory, recursive: true);

    private string Write(string name, string content)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, content);
        return path;
    }

    private Task<string?> ReadAsync(string id) => Page.EvaluateAsync<string>("id => read(id)", id);

    private void Attachment(string path, string body) => Server.Handle(path, context =>
    {
        context.Response.ContentType = "application/octet-stream";
        context.Response.AddHeader("Content-Disposition", "attachment; filename=\"report.txt\"");
        context.Response.OutputStream.Write(Encoding.UTF8.GetBytes(body));
    });

    // Sends the start of a file and holds the rest until the test ends.
    private void Endless(string path, ManualResetEventSlim release) => Server.Handle(path, context =>
    {
        context.Response.ContentType = "application/octet-stream";
        context.Response.AddHeader("Content-Disposition", "attachment; filename=\"slow.bin\"");
        context.Response.SendChunked = true;
        context.Response.OutputStream.Write(new byte[100_000]);
        context.Response.OutputStream.Flush();
        release.Wait(TimeSpan.FromSeconds(30));
    });

    [TestMethod]
    public async Task FilesAreSetFromPathsAndMemory()
    {
        await SetHtmlAsync(Form);
        await Page.GetByLabel("Attachment").SetInputFilesAsync(Write("a.txt", "alpha"));
        Assert.AreEqual("a.txt=alpha", await ReadAsync("one"));
        CollectionAssert.AreEqual(new[] { "input", "change" }, await Page.EvaluateAsync<string[]>("events"));

        await Page.SetInputFilesAsync("#many", new[] { Write("b.txt", "beta"), Write("c.txt", "gamma") });
        Assert.AreEqual("b.txt=beta;c.txt=gamma", await ReadAsync("many"));

        await Page.SetInputFilesAsync("#many", new[] { new FilePayload("m.txt", "text/plain", "memory"u8.ToArray()), new FilePayload("n.txt", "text/plain", []) });
        Assert.AreEqual("m.txt=memory;n.txt=", await ReadAsync("many"));

        await Page.Locator("#many").SetInputFilesAsync(Array.Empty<string>());
        Assert.AreEqual(string.Empty, await ReadAsync("many"));

        await Assert.ThrowsAsync<EvaluationException>(() => Page.SetInputFilesAsync("#text", Write("d.txt", "d")));
        await Assert.ThrowsAsync<EvaluationException>(() => Page.SetInputFilesAsync("#one", new[] { Write("e.txt", "e"), Write("f.txt", "f") }));
        await Assert.ThrowsAsync<FileNotFoundException>(() => Page.SetInputFilesAsync("#one", Path.Combine(_directory, "none")));
    }

    [TestMethod]
    public async Task FileChooserIsReportedInsteadOfShown()
    {
        Server.Route("/u/form", "<button onclick=\"document.getElementById('f').click()\">Upload</button><input id=f type=file hidden multiple>");
        Server.Route("/u/framed", $"<iframe src='{Server.CrossSiteUrl("/u/form")}'></iframe>");
        await Page.GotoAsync(Server.Url("/u/form"));
        var chooser = await Page.RunAndWaitForFileChooserAsync(() => Page.GetByText("Upload").ClickAsync());
        Assert.IsTrue(chooser.IsMultiple);
        await chooser.SetFilesAsync(Write("picked.txt", "p"));
        Assert.AreEqual("picked.txt", await Page.EvaluateAsync<string>("document.getElementById('f').files[0].name"));

        await Page.GotoAsync(Server.Url("/u/framed"));
        var button = Page.FrameLocator("iframe").GetByText("Upload");
        await button.WaitForAsync();
        chooser = await Page.RunAndWaitForFileChooserAsync(() => button.ClickAsync());
        await chooser.SetFilesAsync(new FilePayload("frame.txt", "text/plain", "f"u8.ToArray()));
        Assert.AreEqual("frame.txt", await Page.FrameLocator("iframe").Locator("#f").EvaluateAsync<string>("f => f.files[0].name"));
    }

    [TestMethod]
    public async Task DownloadsAreSavedAndDeletedWithTheContext()
    {
        Attachment("/d/report", "the report");
        Server.Route("/d/page", "<a href=/d/report>same tab</a> <a href=/d/report target=_blank>new tab</a>");
        await Page.GotoAsync(Server.Url("/d/page"));

        var download = await Page.RunAndWaitForDownloadAsync(() => Page.GetByText("same tab").ClickAsync());
        Assert.AreEqual("report.txt", download.SuggestedFilename);
        Assert.AreEqual(Server.Url("/d/report"), download.Url);
        Assert.AreSame(Page, download.Page);
        Assert.IsNull(await download.FailureAsync());
        var saved = Path.Combine(_directory, "nested", "saved.txt");
        await download.SaveAsAsync(saved);
        Assert.AreEqual("the report", await File.ReadAllTextAsync(saved));
        var temporary = await download.PathAsync();

        var popped = await Page.RunAndWaitForDownloadAsync(() => Page.GetByText("new tab").ClickAsync());
        await popped.SaveAsAsync(saved);
        Assert.AreEqual("the report", await File.ReadAllTextAsync(saved));

        Assert.IsTrue(File.Exists(temporary));
        await Context.CloseAsync();
        Assert.IsFalse(File.Exists(temporary));
        Assert.IsTrue(File.Exists(saved));
    }

    [TestMethod]
    public async Task DownloadsInFramesCanBeCancelled()
    {
        using var release = new ManualResetEventSlim();
        Endless("/d/slow", release);
        Server.Route("/d/link", "<a href=/d/slow>get</a>");
        Server.Route("/d/framed", $"<iframe src='{Server.CrossSiteUrl("/d/link")}'></iframe>");
        try
        {
            await Page.GotoAsync(Server.Url("/d/framed"));
            var download = await Page.RunAndWaitForDownloadAsync(() => Page.FrameLocator("iframe").GetByText("get").ClickAsync());
            await download.CancelAsync();
            Assert.AreEqual("canceled", await download.FailureAsync());
            await Assert.ThrowsAsync<WebwrightException>(() => download.PathAsync());
        }
        finally
        {
            release.Set();
        }
    }

    [TestMethod]
    public async Task RefusedDownloadsReportAFailure()
    {
        Attachment("/d/refused", "no");
        Server.Route("/d/refuse", "<a href=/d/refused>get</a>");
        await using var context = await Browser.NewContextAsync(new() { AcceptDownloads = false });
        var page = await context.NewPageAsync();
        await page.GotoAsync(Server.Url("/d/refuse"));
        var download = await page.RunAndWaitForDownloadAsync(() => page.GetByText("get").ClickAsync());
        Assert.IsNotNull(await download.FailureAsync());
    }

    [TestMethod]
    public async Task PersistentAndConnectedBrowsersHandleDownloadsAndUploads()
    {
        Attachment("/d/other", "other browser");
        Server.Route("/d/get", "<a href=/d/other>get</a><input type=file>");
        await using var playwright = await Playwright.CreateAsync();
        var saved = Path.Combine(_directory, "saved.txt");

        Video video;
        var options = new BrowserTypeLaunchPersistentContextOptions { RecordVideoDir = Path.Combine(_directory, "videos") };
        await using (var context = await playwright.Chromium.LaunchPersistentContextAsync(Path.Combine(_directory, "profile"), options))
        {
            var page = context.Pages[0];
            video = page.Video!;
            await page.GotoAsync(Server.Url("/d/get"));
            var download = await page.RunAndWaitForDownloadAsync(() => page.GetByText("get").ClickAsync());
            await download.SaveAsAsync(saved);
            Assert.AreEqual("other browser", await File.ReadAllTextAsync(saved));
            await video.FirstFrame.WaitAsync(TimeSpan.FromSeconds(10));
        }

        await video.SaveAsAsync(Path.Combine(_directory, "persistent.avi"));
        Assert.IsTrue(new FileInfo(video.Path).Length > 1000);

        File.Delete(saved);
        var process = await ChromeProcess.StartAsync(
            ChromeExecutable.Resolve(null),
            ["--remote-debugging-port=0", $"--user-data-dir={Path.Combine(_directory, "foreign")}", "--headless", "--no-first-run", "about:blank"],
            Path.Combine(_directory, "foreign"), TimeSpan.FromSeconds(30), default);
        try
        {
            await using var browser = await playwright.Chromium.ConnectOverCDPAsync(process.WebSocketUrl.ToString(), new() { AcceptDownloads = true });
            foreach (var context in new[] { browser.Contexts[0], await browser.NewContextAsync() })
            {
                var page = await context.NewPageAsync();
                await page.GotoAsync(Server.Url("/d/get"));
                var download = await page.RunAndWaitForDownloadAsync(() => page.GetByText("get").ClickAsync());
                await download.SaveAsAsync(saved);
                Assert.AreEqual("other browser", await File.ReadAllTextAsync(saved));

                // A connected browser gets the content, not the path.
                await page.SetInputFilesAsync("input", Write("remote.txt", "r"));
                Assert.AreEqual("remote.txt", await page.EvaluateAsync<string>("document.querySelector('input').files[0].name"));
                await page.CloseAsync();
            }
        }
        finally
        {
            await process.ShutdownAsync(TimeSpan.Zero);
            process.Dispose();
        }
    }
}
