using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class CaptureTests : BrowserTestBase
{
    private const string Blocks = """
        <style>body { margin: 0; height: 2000px } div { position: absolute; width: 100px; height: 100px }</style>
        <div id=red style="left: 0; top: 0; background: rgb(255, 0, 0)"></div>
        <div id=blue style="left: 200px; top: 0; background: rgb(0, 0, 255)"></div>
        """;

    private static (int Width, int Height) PngSize(byte[] png) =>
        (BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));

    // Decodes the image in the browser.
    private async Task<string> PixelAsync(byte[] image, int x, int y) => (await Page.EvaluateAsync<string>(
        """
        async ({ data, x, y }) => {
          const image = new Image();
          image.src = 'data:image/' + (data.startsWith('/9j') ? 'jpeg' : 'png') + ';base64,' + data;
          await image.decode();
          const canvas = document.createElement('canvas');
          canvas.width = image.width; canvas.height = image.height;
          const context = canvas.getContext('2d');
          context.drawImage(image, 0, 0);
          return context.getImageData(x, y, 1, 1).data.join(',');
        }
        """,
        new { data = Convert.ToBase64String(image), x, y }))!;

    [TestMethod]
    public async Task JpegQualityAndClipAreApplied()
    {
        await SetHtmlAsync(Blocks + "<p style='margin-top: 150px'>" + string.Concat(Enumerable.Repeat("Lorem ipsum dolor sit amet. ", 200)));
        var low = await Page.ScreenshotAsync(new() { Type = ScreenshotType.Jpeg, Quality = 10 });
        var high = await Page.ScreenshotAsync(new() { Type = ScreenshotType.Jpeg, Quality = 100 });
        CollectionAssert.AreEqual(new byte[] { 0xFF, 0xD8, 0xFF }, low.Take(3).ToArray());
        Assert.IsTrue(high.Length > low.Length * 2, $"{low.Length} and {high.Length}");

        var clip = await Page.ScreenshotAsync(new() { Clip = new BoundingBox(200, 0, 60, 40) });
        Assert.AreEqual((60, 40), PngSize(clip));
        Assert.AreEqual("0,0,255,255", await PixelAsync(clip, 5, 5));

        await Page.EvaluateAsync<object>("window.scrollTo(0, 50)");
        var scrolled = await Page.ScreenshotAsync(new() { Clip = new BoundingBox(0, 40, 20, 20) });
        Assert.AreEqual("255,0,0,255", await PixelAsync(scrolled, 5, 5));
        Assert.AreEqual("255,255,255,255", await PixelAsync(scrolled, 5, 15));
        var full = await Page.ScreenshotAsync(new() { FullPage = true, Clip = new BoundingBox(0, 90, 20, 20) });
        Assert.AreEqual("255,0,0,255", await PixelAsync(full, 5, 5));
        Assert.AreEqual("255,255,255,255", await PixelAsync(full, 5, 15));

        await Assert.ThrowsAsync<ArgumentException>(() => Page.ScreenshotAsync(new() { Quality = 50 }));
    }

    [TestMethod]
    public async Task MasksCoverElementsAndAreRemovedAfterwards()
    {
        Server.Route("/c/inner", "<body style='margin:0'><div style='width:100px;height:100px;background:black'></div>");
        await Page.GotoAsync(Server.Url("/c/inner"));
        await Page.SetContentAsync(Blocks + $"<iframe src='{Server.CrossSiteUrl("/c/inner")}' style='position:absolute;left:400px;top:0;border:0;width:100px;height:100px'></iframe>");
        var frameBlock = Page.FrameLocator("iframe").Locator("div");
        await frameBlock.WaitForAsync();

        var masked = await Page.ScreenshotAsync(new() { Mask = [Page.Locator("#red"), frameBlock], MaskColor = "#00FF00" });
        Assert.AreEqual("0,255,0,255", await PixelAsync(masked, 50, 50));
        Assert.AreEqual("0,0,255,255", await PixelAsync(masked, 250, 50));
        Assert.AreEqual("0,255,0,255", await PixelAsync(masked, 450, 50));
        Assert.AreEqual(0, await Page.Locator("#__webwright_mask").CountAsync());
        Assert.AreEqual("255,0,0,255", await PixelAsync(await Page.ScreenshotAsync(), 50, 50));

        var element = await Page.Locator("#blue").ScreenshotAsync(new() { Mask = [Page.Locator("#blue")], MaskColor = "black" });
        Assert.AreEqual((100, 100), PngSize(element));
        Assert.AreEqual("0,0,0,255", await PixelAsync(element, 50, 50));
    }

    [TestMethod]
    public async Task BackgroundCanBeOmitted()
    {
        await SetHtmlAsync(Blocks);
        Assert.AreEqual("255,255,255,255", await PixelAsync(await Page.ScreenshotAsync(), 150, 50));
        var transparent = await Page.ScreenshotAsync(new() { OmitBackground = true });
        Assert.AreEqual("0,0,0,0", await PixelAsync(transparent, 150, 50));
        Assert.AreEqual("255,0,0,255", await PixelAsync(transparent, 50, 50));
        Assert.AreEqual("255,255,255,255", await PixelAsync(await Page.ScreenshotAsync(), 150, 50));
    }

    [TestMethod]
    public async Task AnimationsAreFinishedOrRewoundWhenDisabled()
    {
        await SetHtmlAsync("""
            <style>
              body { margin: 0 } div { width: 100px; height: 100px; background: red }
              @keyframes to-blue { from { background: red } to { background: blue } }
              #finite { animation: to-blue 100s forwards }
              #endless { animation: to-blue 100s infinite; background: rgb(0, 128, 0) }
            </style>
            <div id=finite></div><div id=endless></div>
            <script>window.ended = false; finite.addEventListener('animationend', () => ended = true)</script>
            """);
        var shot = await Page.ScreenshotAsync(new() { Animations = ScreenshotAnimations.Disabled });
        Assert.AreEqual("0,0,255,255", await PixelAsync(shot, 50, 50));
        Assert.AreEqual("0,128,0,255", await PixelAsync(shot, 50, 150));
        await Page.WaitForFunctionAsync("ended && endless.getAnimations().length === 1 && endless.getAnimations()[0].playState === 'running'");
    }

    [TestMethod]
    public async Task PdfHasThePaperAndPagesAskedFor()
    {
        await SetHtmlAsync("<title>Doc</title><p style='break-after: page'>one</p><p style='break-after: page'>two</p><p>three</p>");
        static string Text(byte[] pdf) => Encoding.Latin1.GetString(pdf);
        static int Pages(byte[] pdf) => Regex.Matches(Text(pdf), @"/Type\s*/Page\b(?!s)").Count;
        static (double, double) MediaBox(byte[] pdf)
        {
            var box = Regex.Match(Text(pdf), @"/MediaBox\s*\[0 0 ([0-9.]+) ([0-9.]+)\]");
            return (Math.Round(double.Parse(box.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)),
                Math.Round(double.Parse(box.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)));
        }

        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            var letter = await Page.PdfAsync(new() { Path = path });
            StringAssert.StartsWith(Text(letter), "%PDF-");
            Assert.AreEqual(3, Pages(letter));
            Assert.AreEqual((612d, 792d), MediaBox(letter));
            CollectionAssert.AreEqual(letter, await File.ReadAllBytesAsync(path));
        }
        finally
        {
            File.Delete(path);
        }

        var custom = await Page.PdfAsync(new() { Width = "4in", Height = "10cm", PageRanges = "2", Margin = new("5mm", "20px") });
        Assert.AreEqual(1, Pages(custom));
        var (width, height) = MediaBox(custom);
        Assert.AreEqual(288, width, 1);
        Assert.AreEqual(283, height, 1);

        var landscape = MediaBox(await Page.PdfAsync(new() { Format = "A4", Landscape = true }));
        Assert.IsTrue(landscape.Item1 > landscape.Item2);
        await Assert.ThrowsAsync<ArgumentException>(() => Page.PdfAsync(new() { Format = "B9" }));
    }

    [TestMethod]
    public async Task VideoIsAMotionJpegAvi()
    {
        var directory = Directory.CreateTempSubdirectory("webwright-video-").FullName;
        try
        {
            var context = await Browser.NewContextAsync(new() { RecordVideoDir = directory, ViewportSize = new(640, 480), RecordVideoSize = new(320, 320) });
            var page = await context.NewPageAsync();
            await page.SetContentAsync("<body style='background: rgb(255, 0, 0)'>");
            await Task.Delay(500);
            await page.EvaluateAsync<object>("document.body.style.background = 'rgb(0, 0, 255)'");
            await Task.Delay(1500);
            var video = page.Video!;
            Assert.IsNull(Page.Video);
            await context.CloseAsync();

            var saved = Path.Combine(directory, "copy.avi");
            await video.SaveAsAsync(saved);
            var file = await File.ReadAllBytesAsync(saved);
            string Tag(int offset) => Encoding.ASCII.GetString(file, offset, 4);
            int Number(int offset) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset));
            Assert.AreEqual("RIFF", Tag(0));
            Assert.AreEqual(file.Length - 8, Number(4));
            Assert.AreEqual("AVI ", Tag(8));
            Assert.AreEqual(40_000, Number(32), "25 frames per second");
            var frames = Number(48);
            Assert.IsTrue(frames is > 40 and < 120, $"{frames} frames for about two seconds");
            Assert.AreEqual((320, 240), (Number(64), Number(68)));

            // Every index entry points at a chunk of that length; decode the first and the last image.
            var movi = 220;
            Assert.AreEqual("movi", Tag(movi));
            var index = movi + Number(movi - 4);
            Assert.AreEqual("idx1", Tag(index));
            Assert.AreEqual(frames * 16, Number(index + 4));
            var images = new List<byte[]>();
            for (var i = 0; i < frames; i++)
            {
                var entry = index + 8 + (i * 16);
                var chunk = movi + Number(entry + 8);
                var length = Number(entry + 12);
                Assert.AreEqual("00dc", Tag(chunk));
                Assert.AreEqual(length, Number(chunk + 4));
                if (length > 0)
                {
                    images.Add(file.AsSpan(chunk + 8, length).ToArray());
                }
            }

            var first = (await PixelAsync(images[0], 100, 100)).Split(',').Select(int.Parse).ToArray();
            var last = (await PixelAsync(images[^1], 100, 100)).Split(',').Select(int.Parse).ToArray();
            Assert.IsTrue(last[2] > 200 && last[0] < 60, $"last frame {string.Join(',', last)}");
            Assert.IsTrue(images.Count >= 2 && (first[0] > 200 || first.Take(3).All(c => c > 200)), $"first frame {string.Join(',', first)}");
            await video.DeleteAsync();
            Assert.IsFalse(File.Exists(video.Path));

            // Kept for checking the file with the system's media tools.
            if (Environment.GetEnvironmentVariable("WEBWRIGHT_KEEP_VIDEO") is { } keep)
            {
                File.Copy(saved, keep, overwrite: true);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task VideoIsFinishedWhenAPageOrThePopupCloses()
    {
        var directory = Directory.CreateTempSubdirectory("webwright-video-").FullName;
        try
        {
            await using var context = await Browser.NewContextAsync(new() { RecordVideoDir = directory });
            var page = await context.NewPageAsync();
            var popup = await page.RunAndWaitForPopupAsync(() => page.EvaluateAsync<object>("void window.open('about:blank')"));
            await popup.SetContentAsync("<h1>popup</h1>");
            await Task.Delay(300);
            await popup.CloseAsync();
            var file = await File.ReadAllBytesAsync(popup.Video!.Path);
            Assert.IsTrue(file.Length > 1000);
            Assert.AreEqual(file.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4)));
            Assert.AreNotEqual(popup.Video!.Path, page.Video!.Path);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
