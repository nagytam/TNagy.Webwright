using System.Globalization;
using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Screenshots, PDF files and video.</summary>
public sealed partial class Page
{
    // Finishes what runs, rewinds what never ends, and leaves a list of the latter to restart.
    private const string StopAnimations = """
(() => {
  const paused = [];
  const roots = [document];
  for (let i = 0; i < roots.length; i++)
    for (const element of roots[i].querySelectorAll('*'))
      if (element.shadowRoot) roots.push(element.shadowRoot);
  const animations = new Set();
  for (const root of roots)
    for (const animation of root.getAnimations()) animations.add(animation);
  for (const animation of animations) {
    if (!animation.effect || animation.playbackRate === 0) continue;
    if (Number.isFinite(animation.effect.getComputedTiming().endTime)) {
      try { animation.finish(); } catch (e) { }
    } else if (animation.playState === 'running') {
      animation.cancel();
      paused.push(animation);
    }
  }
  window.__webwright_animations = paused;
})()
""";

    private const string ResumeAnimations =
        "(() => { for (const a of window.__webwright_animations || []) a.play(); delete window.__webwright_animations; })()";

    // One capture at a time: they share masks, the background override and paused animations.
    private readonly SemaphoreSlim _capture = new(1, 1);

    /// <summary>The recording of this page; null unless <see cref="BrowserNewContextOptions.RecordVideoDir"/> is set.</summary>
    public Video? Video { get; private set; }

    // Whether a trace started the screencast, which a video recording otherwise owns.
    private int _traceScreencast;

    private global::TNagy.Webwright.Screencast? _screencast;

    /// <summary>Frames and annotations for this page. See <see cref="IScreencast"/>.</summary>
    public IScreencast Screencast => ScreencastOrCreate;

    internal global::TNagy.Webwright.Screencast ScreencastOrCreate =>
        _screencast ??= new global::TNagy.Webwright.Screencast(this);

    /// <summary>Raised for every frame of the browser's screencast, with the JPEG data.</summary>
    internal event Action<ScreencastFrame>? ScreencastFrameReceived;

    internal void RaiseScreencastFrame(ScreencastFrame frame) => ScreencastFrameReceived?.Invoke(frame);

    /// <summary>Builds a frame from the CDP event: the metadata gives the viewport and the time, in seconds.</summary>
    private static ScreencastFrame ScreencastFrameOf(byte[] jpeg, System.Text.Json.JsonElement parameters)
    {
        var metadata = parameters.TryGetProperty("metadata", out var m) ? m : default;
        double Number(string name) => metadata.ValueKind == System.Text.Json.JsonValueKind.Object
            && metadata.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetDouble() : 0;
        return new ScreencastFrame
        {
            Data = jpeg,
            Timestamp = Number("timestamp") * 1000,
            ViewportWidth = (int)Number("deviceWidth"),
            ViewportHeight = (int)Number("deviceHeight"),
        };
    }

    /// <summary>The WebMCP tools of the main frame. See <see cref="IWebMCP"/>.</summary>
    public IWebMCP Webmcp => MainFrame.Webmcp;

    internal Task StartTraceScreencastAsync(CancellationToken cancellationToken) =>
        Video is null && Interlocked.Exchange(ref _traceScreencast, 1) == 0
            ? Session.SendAsync("Page.startScreencast", new { format = "jpeg", quality = 60, maxWidth = 800, maxHeight = 800 }, cancellationToken)
            : Task.CompletedTask;

    internal async Task StopTraceScreencastAsync()
    {
        if (Interlocked.Exchange(ref _traceScreencast, 0) == 0)
        {
            return;
        }

        try
        {
            await Session.SendAsync("Page.stopScreencast").ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The page is closed.
        }
    }

    /// <summary>Captures the viewport, the whole page or a part of it, as PNG or JPEG.</summary>
    public async Task<byte[]> ScreenshotAsync(ScreenshotOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ScreenshotOptions();
        Func<CancellationToken, Task<BoundingBox>>? clip = null;
        if (options.Clip is { } area)
        {
            if (area.Width <= 0 || area.Height <= 0)
            {
                throw new ArgumentException("A clip needs a positive width and height.", nameof(options));
            }

            // Relative to the viewport, or with FullPage to the document.
            clip = async ct =>
            {
                var scroll = options.FullPage ? default : await ScrollOffsetAsync(ct).ConfigureAwait(false);
                return area with { X = area.X + scroll.X, Y = area.Y + scroll.Y };
            };
        }

        byte[] bytes = [];
        await Waiter.WithTimeoutAsync(options.Timeout ?? DefaultTimeout, "taking a screenshot", async ct =>
        {
            bytes = await CaptureAsync(options, clip, ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        if (options.Path is { } path)
        {
            await File.WriteAllBytesAsync(path, bytes, cancellationToken).ConfigureAwait(false);
        }

        return bytes;
    }

    /// <summary>Prints the page to PDF. The page renders with print styles unless <see cref="EmulateMediaAsync"/> says otherwise.</summary>
    public async Task<byte[]> PdfAsync(PdfOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new PdfOptions();
        double width = 8.5, height = 11;
        if (options.Format is { } format)
        {
            (width, height) = format.ToUpperInvariant() switch
            {
                "LETTER" => (8.5, 11.0),
                "LEGAL" => (8.5, 14.0),
                "TABLOID" => (11.0, 17.0),
                "LEDGER" => (17.0, 11.0),
                "A0" => (33.1, 46.8),
                "A1" => (23.4, 33.1),
                "A2" => (16.54, 23.4),
                "A3" => (11.7, 16.54),
                "A4" => (8.27, 11.7),
                "A5" => (5.83, 8.27),
                "A6" => (4.13, 5.83),
                _ => throw new ArgumentException($"Unknown paper format \"{format}\".", nameof(options)),
            };
        }
        else
        {
            width = Inches(options.Width) ?? width;
            height = Inches(options.Height) ?? height;
        }

        var margin = options.Margin ?? new PdfMargin();
        var response = await Session.SendAsync(
            "Page.printToPDF",
            new
            {
                landscape = options.Landscape,
                displayHeaderFooter = options.DisplayHeaderFooter,
                headerTemplate = options.HeaderTemplate,
                footerTemplate = options.FooterTemplate,
                printBackground = options.PrintBackground,
                scale = options.Scale,
                paperWidth = width,
                paperHeight = height,
                marginTop = Inches(margin.Top) ?? 0,
                marginRight = Inches(margin.Right) ?? 0,
                marginBottom = Inches(margin.Bottom) ?? 0,
                marginLeft = Inches(margin.Left) ?? 0,
                pageRanges = options.PageRanges,
                preferCSSPageSize = options.PreferCssPageSize,
                generateTaggedPDF = options.Tagged,
                generateDocumentOutline = options.Outline,
            },
            cancellationToken).ConfigureAwait(false);
        var bytes = response.GetProperty("data").GetBytesFromBase64();
        if (options.Path is { } path)
        {
            await File.WriteAllBytesAsync(path, bytes, cancellationToken).ConfigureAwait(false);
        }

        return bytes;
    }

    // "10px", "2cm", "1in", "5mm"; a number without a unit is in pixels.
    private static double? Inches(string? length)
    {
        if (length is null)
        {
            return null;
        }

        var match = Regex.Match(length, @"^\s*([0-9]*\.?[0-9]+)\s*(px|in|cm|mm)?\s*$");
        if (!match.Success)
        {
            throw new ArgumentException($"\"{length}\" is not a length such as \"10px\", \"2cm\" or \"1in\".");
        }

        var value = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        return match.Groups[2].Value switch
        {
            "in" => value,
            "cm" => value / 2.54,
            "mm" => value / 25.4,
            _ => value / 96,
        };
    }

    internal async Task<(double X, double Y)> ScrollOffsetAsync(CancellationToken cancellationToken)
    {
        var scroll = await EvaluateAsync<double[]>("[window.scrollX, window.scrollY]", cancellationToken).ConfigureAwait(false);
        return (scroll![0], scroll[1]);
    }

    /// <summary>Captures with the options applied. The clip, in document coordinates, is measured after that.</summary>
    internal async Task<byte[]> CaptureAsync(ScreenshotOptions options, Func<CancellationToken, Task<BoundingBox>>? clip, CancellationToken cancellationToken)
    {
        var type = options.Type
            ?? (options.Path is { } path && Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" ? ScreenshotType.Jpeg : ScreenshotType.Png);
        if (options.Quality is { } quality && (type != ScreenshotType.Jpeg || quality is < 0 or > 100))
        {
            throw new ArgumentException("Quality is a number from 0 to 100 and applies to JPEG only.", nameof(options));
        }

        await _capture.WaitAsync(cancellationToken).ConfigureAwait(false);
        var frames = Array.Empty<Frame>();
        var transparent = false;
        var masked = false;
        try
        {
            if (options.Animations == ScreenshotAnimations.Disabled)
            {
                frames = Frames.ToArray();
                await InFramesAsync(frames, StopAnimations, cancellationToken).ConfigureAwait(false);
            }

            if (options.OmitBackground && type == ScreenshotType.Png)
            {
                transparent = true;
                await Session.SendAsync(
                    "Emulation.setDefaultBackgroundColorOverride", new { color = new { r = 0, g = 0, b = 0, a = 0 } }, cancellationToken).ConfigureAwait(false);
            }

            if (options.Mask is { Count: > 0 } mask)
            {
                masked = true;
                await AddMasksAsync(mask, options.MaskColor, cancellationToken).ConfigureAwait(false);
            }

            var area = clip is null ? null : await clip(cancellationToken).ConfigureAwait(false);
            var response = await Session.SendAsync(
                "Page.captureScreenshot",
                new
                {
                    format = type == ScreenshotType.Jpeg ? "jpeg" : "png",
                    quality = type == ScreenshotType.Jpeg ? options.Quality ?? 80 : (int?)null,
                    clip = area is null ? null : new { x = area.X, y = area.Y, width = area.Width, height = area.Height, scale = 1 },
                    captureBeyondViewport = options.FullPage || area is not null,
                },
                cancellationToken).ConfigureAwait(false);
            return response.GetProperty("data").GetBytesFromBase64();
        }
        finally
        {
            try
            {
                if (masked)
                {
                    await EvaluateRemoteAsync("document.getElementById('__webwright_mask')?.remove()", true, CancellationToken.None).ConfigureAwait(false);
                }

                if (transparent)
                {
                    await Session.SendAsync("Emulation.setDefaultBackgroundColorOverride").ConfigureAwait(false);
                }

                await InFramesAsync(frames, ResumeAnimations, CancellationToken.None).ConfigureAwait(false);
            }
            catch (WebwrightException)
            {
                // The page went away.
            }
            finally
            {
                _capture.Release();
            }
        }
    }

    private static async Task InFramesAsync(IReadOnlyList<Frame> frames, string expression, CancellationToken cancellationToken)
    {
        foreach (var frame in frames)
        {
            try
            {
                await frame.EvaluateRemoteAsync(expression, returnByValue: true, cancellationToken).ConfigureAwait(false);
            }
            catch (CdpException) when (!frame.IsMainFrame)
            {
                // The frame went away.
            }
        }
    }

    private async Task AddMasksAsync(IReadOnlyList<Locator> locators, string color, CancellationToken cancellationToken)
    {
        var boxes = new List<BoundingBox>();
        foreach (var locator in locators)
        {
            if (locator.Page != this)
            {
                throw new ArgumentException("Masks must be locators of the captured page.", nameof(locators));
            }

            foreach (var match in await locator.AllAsync(cancellationToken).ConfigureAwait(false))
            {
                var (count, element) = await match.ResolveAsync(cancellationToken).ConfigureAwait(false);
                using var owned = match.Lease(element);
                if (count == 1)
                {
                    var box = await element!.ViewportBoxAsync(cancellationToken).ConfigureAwait(false);
                    if (box.Width > 0 && box.Height > 0)
                    {
                        boxes.Add(box);
                    }
                }
            }
        }

        // A popover is drawn above dialogs. Styles are set through CSSOM, which a content security policy allows.
        await EvaluateAsync<bool>(
            """
(args) => {
  const host = document.createElement('div');
  host.id = '__webwright_mask';
  host.popover = 'manual';
  const set = (element, styles) => { for (const [k, v] of Object.entries(styles)) element.style.setProperty(k, v, 'important'); };
  set(host, { position: 'absolute', inset: 'auto', left: '0', top: '0', width: '0', height: '0', margin: '0', padding: '0',
    border: '0', overflow: 'visible', background: 'transparent', 'pointer-events': 'none', 'z-index': '2147483647' });
  document.documentElement.appendChild(host);
  const origin = host.getBoundingClientRect();
  for (const box of args.boxes) {
    const mask = host.appendChild(document.createElement('div'));
    set(mask, { position: 'absolute', left: (box.x - origin.left) + 'px', top: (box.y - origin.top) + 'px',
      width: box.width + 'px', height: box.height + 'px', 'background-color': args.color });
  }
  try { host.showPopover(); } catch (e) { }
  return new Promise((done) => { host.getBoundingClientRect(); done(true); });
}
""",
            new { boxes, color },
            cancellationToken).ConfigureAwait(false);
    }
}
