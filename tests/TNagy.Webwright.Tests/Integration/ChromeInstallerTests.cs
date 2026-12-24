using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright.Tests.Integration;

/// <summary>Download behavior against a local fake version list and fake archives. No real browser is downloaded.</summary>
[TestClass]
public sealed class ChromeInstallerTests
{
    private const string Version = "150.0.1.2";
    private const string Script = "#!/bin/sh\necho fake-chrome\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "webwright-install-" + Guid.NewGuid().ToString("N"));
    private FakeDownloads _server = null!;

    public TestContext TestContext { get; set; } = null!;

    private static string Platform => ChromeInstaller.CurrentPlatform()!;

    private static string Executable => ChromeInstaller.ExecutablePath(Platform).Replace('\\', '/');

    private string Cache => Path.Combine(_root, "cache");

    [TestInitialize]
    public void SetUp()
    {
        Directory.CreateDirectory(_root);
        _server = new FakeDownloads();
    }

    [TestCleanup]
    public void TearDown()
    {
        _server.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private ChromeInstallerOptions Options() => new()
    {
        CacheDirectory = Cache,
        UseInstalledChrome = false,
        VersionsUrl = _server.Url("/versions.json"),
    };

    private void Publish(byte[] archive, string? platform = null, string version = Version, string? downloadUrl = null)
    {
        var url = downloadUrl ?? _server.Url("/chrome.zip").ToString();
        var builds = new[] { new { platform = platform ?? Platform, url } };
        _server.Routes["/versions.json"] = JsonSerializer.SerializeToUtf8Bytes(
            new { channels = new { Stable = new { version, downloads = new { chrome = builds } } } });
        _server.Routes["/chrome.zip"] = archive;
    }

    private static byte[] Zip(params (string Name, string Content, int UnixMode)[] entries)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content, mode) in entries)
            {
                var entry = archive.CreateEntry(name);
                entry.ExternalAttributes = mode << 16;
                using var writer = new StreamWriter(entry.Open());
                writer.Write(content);
            }
        }

        return stream.ToArray();
    }

    private static (string, string, int) File755(string name) => (name, Script, 0x81ED);

    private static (string, string, int) Link(string name, string target) => (name, target, 0xA1FF);

    private void AssertNothingInstalled()
    {
        var chrome = Path.Combine(Cache, "chrome");
        Assert.IsFalse(Directory.Exists(chrome) && Directory.EnumerateDirectories(chrome).Any(), "Partial install left behind.");
    }

    [TestMethod]
    public async Task EnsureInstalled_DownloadsOnce_ReportsProgress_AndReusesTheCache()
    {
        Publish(Zip(File755(Executable)));
        var reports = new ConcurrentQueue<ChromeInstallProgress>();

        var path = await ChromeInstaller.EnsureInstalledAsync(Options(), new SynchronousProgress(reports.Enqueue), TestContext.CancellationToken);
        var again = await ChromeInstaller.EnsureInstalledAsync(Options(), cancellationToken: TestContext.CancellationToken);

        Assert.AreEqual(path, again);
        Assert.AreEqual(Script, File.ReadAllText(path));
        StringAssert.StartsWith(path, Cache);
        StringAssert.Contains(path, Version);
        Assert.AreEqual(1, _server.Count("/chrome.zip"));
        Assert.AreEqual(1, _server.Count("/versions.json"));
        Assert.IsTrue(reports.Any(r => r.Stage == ChromeInstallStage.Downloading && r.Fraction == 1));
        Assert.AreEqual(ChromeInstallStage.Extracting, reports.Last().Stage);
    }

    [TestMethod]
    public async Task EnsureInstalled_ConcurrentCallers_DownloadOnce()
    {
        Publish(Zip(File755(Executable)));

        var paths = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => Task.Run(() => ChromeInstaller.EnsureInstalledAsync(Options()), TestContext.CancellationToken)));

        Assert.HasCount(1, paths.Distinct().ToArray());
        Assert.AreEqual(1, _server.Count("/chrome.zip"));
    }

    [TestMethod]
    public async Task EnsureInstalled_UsesInstalledChromeWithoutNetwork()
    {
        var saved = Environment.GetEnvironmentVariable(ChromeExecutable.EnvironmentVariable);
        var installed = Path.Combine(_root, "my-chrome");
        File.WriteAllText(installed, "x");
        try
        {
            Environment.SetEnvironmentVariable(ChromeExecutable.EnvironmentVariable, installed);
            var options = Options();
            options.UseInstalledChrome = true;

            Assert.AreEqual(installed, await ChromeInstaller.EnsureInstalledAsync(options, cancellationToken: TestContext.CancellationToken));
            Assert.AreEqual(0, _server.Count("/versions.json"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ChromeExecutable.EnvironmentVariable, saved);
        }
    }

    [TestMethod]
    public async Task EnsureInstalled_KeepsExecutableBitsAndSymlinks()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Unix permissions and links do not apply on Windows.");
        }

        var folder = "chrome-" + Platform;
        Publish(Zip(
            File755(Executable),
            File755($"{folder}/lib/Versions/1/helper"),
            Link($"{folder}/lib/Versions/Current", "1"),
            Link($"{folder}/lib/helper", "Versions/Current/helper")));

        var path = await ChromeInstaller.EnsureInstalledAsync(Options(), cancellationToken: TestContext.CancellationToken);
        var install = path[..(path.Length - Executable.Length)];
        var link = Path.Combine(install, folder, "lib", "helper");

        Assert.AreEqual("Versions/Current/helper", new FileInfo(link).LinkTarget);
        foreach (var program in new[] { path, link })
        {
            using var process = Process.Start(new ProcessStartInfo(program) { RedirectStandardOutput = true })!;
            Assert.AreEqual("fake-chrome\n", await process.StandardOutput.ReadToEndAsync(TestContext.CancellationToken));
        }
    }

    [TestMethod]
    [DataRow("../escaped")]
    [DataRow("a/../../escaped")]
    [DataRow("/escaped")]
    public async Task EnsureInstalled_RejectsZipSlip(string name)
    {
        Publish(Zip(File755(Executable), File755(name)));

        await Assert.ThrowsExactlyAsync<WebwrightException>(
            () => ChromeInstaller.EnsureInstalledAsync(Options(), cancellationToken: TestContext.CancellationToken));

        AssertNothingInstalled();
        Assert.IsFalse(File.Exists(Path.Combine(Cache, "chrome", "escaped")));
    }

    [TestMethod]
    [DataRow("..")]
    [DataRow("/etc")]
    [DataRow("sub/../../..")]
    [DataRow("self/..")]
    public async Task EnsureInstalled_RejectsEscapingSymlinks(string target)
    {
        // "self/.." looks harmless as text but leaves the root once "self" (a link to ".") is followed.
        Publish(Zip(File755(Executable), Link("self", "."), Link("evil", target)));

        await Assert.ThrowsExactlyAsync<WebwrightException>(
            () => ChromeInstaller.EnsureInstalledAsync(Options(), cancellationToken: TestContext.CancellationToken));

        AssertNothingInstalled();
    }

    [TestMethod]
    public async Task EnsureInstalled_RejectsLinksThatReferToLinksInAnotherCase()
    {
        Publish(Zip(File755(Executable), Link("deep", "a/b/c"), Link("evil", "DEEP/../..")));

        await Assert.ThrowsExactlyAsync<WebwrightException>(
            () => ChromeInstaller.EnsureInstalledAsync(Options(), cancellationToken: TestContext.CancellationToken));

        AssertNothingInstalled();
    }

    [TestMethod]
    public async Task EnsureInstalled_RejectsFilesPlacedThroughSymlinks()
    {
        Publish(Zip(File755(Executable), Link("dir", "."), File755("dir/file")));

        await Assert.ThrowsExactlyAsync<WebwrightException>(
            () => ChromeInstaller.EnsureInstalledAsync(Options(), cancellationToken: TestContext.CancellationToken));

        AssertNothingInstalled();
    }

    [TestMethod]
    public async Task EnsureInstalled_FailedDownloads_LeaveNothing_AndCanBeRetried()
    {
        Publish([1, 2, 3]);
        await Assert.ThrowsExactlyAsync<WebwrightException>(
            () => ChromeInstaller.EnsureInstalledAsync(Options(), cancellationToken: TestContext.CancellationToken));
        AssertNothingInstalled();

        Publish(Zip(File755("unexpected/layout")));
        await Assert.ThrowsExactlyAsync<WebwrightException>(
            () => ChromeInstaller.EnsureInstalledAsync(Options(), cancellationToken: TestContext.CancellationToken));
        AssertNothingInstalled();

        Publish(Zip(File755(Executable)));
        Assert.IsTrue(File.Exists(await ChromeInstaller.EnsureInstalledAsync(Options(), cancellationToken: TestContext.CancellationToken)));
    }

    [TestMethod]
    public async Task EnsureInstalled_Cancelled_LeavesNothing()
    {
        Publish(Zip(File755(Executable)));
        using var cts = new CancellationTokenSource();
        var progress = new SynchronousProgress(_ => cts.Cancel());

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => ChromeInstaller.EnsureInstalledAsync(Options(), progress, cts.Token));

        AssertNothingInstalled();
    }

    [TestMethod]
    public async Task EnsureInstalled_FailsClearly_WhenThereIsNoBuildForThePlatform()
    {
        Publish(Zip(File755(Executable)), platform: "amiga");

        var ex = await Assert.ThrowsExactlyAsync<WebwrightException>(
            () => ChromeInstaller.EnsureInstalledAsync(Options(), cancellationToken: TestContext.CancellationToken));

        StringAssert.Contains(ex.Message, Platform);
        Assert.AreEqual(0, _server.Count("/chrome.zip"));
    }

    [TestMethod]
    [DataRow("../../x", null)]
    [DataRow(Version, "http://example.invalid/chrome.zip")]
    public async Task EnsureInstalled_RejectsUnsafeVersionList(string version, string? url)
    {
        Publish(Zip(File755(Executable)), version: version, downloadUrl: url);

        await Assert.ThrowsExactlyAsync<WebwrightException>(
            () => ChromeInstaller.EnsureInstalledAsync(Options(), cancellationToken: TestContext.CancellationToken));

        AssertNothingInstalled();
    }

    [TestMethod]
    public async Task Resolution_FindsTheDownload_WhenNoChromeIsInstalled()
    {
        Publish(Zip(File755(Executable)));
        var path = await ChromeInstaller.EnsureInstalledAsync(Options(), cancellationToken: TestContext.CancellationToken);

        // Pretend nothing but other Chromium browsers is installed: the download still wins over them.
        var found = ChromeExecutable.TryFind(candidate => ChromeExecutable.IsEdge(candidate), Cache);

        Assert.AreEqual(path, found);
    }

    [TestMethod]
    public void PlatformName_MatchesChromeForTestingNames()
    {
        var windows10 = new System.Version(10, 0, 19045);
        var windows11 = new System.Version(10, 0, 22631);

        Assert.AreEqual("mac-arm64", ChromeInstaller.PlatformName(OSPlatform.OSX, Architecture.Arm64, windows10));
        Assert.AreEqual("mac-x64", ChromeInstaller.PlatformName(OSPlatform.OSX, Architecture.X64, windows10));
        Assert.AreEqual("linux64", ChromeInstaller.PlatformName(OSPlatform.Linux, Architecture.X64, windows10));
        Assert.AreEqual("win32", ChromeInstaller.PlatformName(OSPlatform.Windows, Architecture.X86, windows10));
        Assert.AreEqual("win64", ChromeInstaller.PlatformName(OSPlatform.Windows, Architecture.Arm64, windows11));
        Assert.IsNull(ChromeInstaller.PlatformName(OSPlatform.Windows, Architecture.Arm64, windows10));
        Assert.IsNull(ChromeInstaller.PlatformName(OSPlatform.Linux, Architecture.Arm, windows10));
    }

    private sealed class SynchronousProgress(Action<ChromeInstallProgress> report) : IProgress<ChromeInstallProgress>
    {
        public void Report(ChromeInstallProgress value) => report(value);
    }

    /// <summary>A localhost HTTP server for binary responses.</summary>
    private sealed class FakeDownloads : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly ConcurrentQueue<string> _requests = new();
        private readonly int _port;

        public FakeDownloads()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            _port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            _listener.Prefixes.Add($"http://localhost:{_port}/");
            _listener.Start();
            _ = Task.Run(ServeAsync);
        }

        public ConcurrentDictionary<string, byte[]> Routes { get; } = new();

        public Uri Url(string path) => new($"http://localhost:{_port}{path}");

        public int Count(string path) => _requests.Count(p => p == path);

        public void Dispose() => _listener.Close();

        private async Task ServeAsync()
        {
            while (true)
            {
                try
                {
                    var context = await _listener.GetContextAsync();
                    var path = context.Request.Url!.AbsolutePath;
                    _requests.Enqueue(path);
                    var body = Routes.GetValueOrDefault(path);
                    context.Response.StatusCode = body is null ? 404 : 200;
                    context.Response.ContentLength64 = body?.Length ?? 0;
                    if (body is not null)
                    {
                        await context.Response.OutputStream.WriteAsync(body);
                    }

                    context.Response.Close();
                }
                catch (Exception) when (!_listener.IsListening)
                {
                    return;
                }
                catch (HttpListenerException)
                {
                    // The client went away.
                }
            }
        }
    }
}
