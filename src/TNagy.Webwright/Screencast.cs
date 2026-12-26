using System.Net;
using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Captures a page's frames and draws annotations over it.</summary>
public interface IScreencast
{
    /// <summary>Starts delivering JPEG frames to <see cref="ScreencastStartOptions.OnFrame"/>. Disposing the result stops it.</summary>
    Task<IAsyncDisposable> StartAsync(ScreencastStartOptions options, CancellationToken cancellationToken = default);

    /// <summary>Stops the screencast.</summary>
    Task StopAsync(CancellationToken cancellationToken = default);

    /// <summary>Adds an overlay with the given HTML until the result is disposed, or until <see cref="ScreencastShowOverlayOptions.Duration"/> passes.</summary>
    Task<IAsyncDisposable> ShowOverlayAsync(string html, ScreencastShowOverlayOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Shows a title, with an optional description, over a blurred backdrop, and returns once it is removed.</summary>
    Task ShowChapterAsync(string title, ScreencastShowChapterOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Annotates the elements that actions interact with, until the result is disposed.</summary>
    Task<IAsyncDisposable> ShowActionsAsync(ScreencastShowActionsOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Shows the overlays again after <see cref="HideOverlaysAsync"/>.</summary>
    Task ShowOverlaysAsync(CancellationToken cancellationToken = default);

    /// <summary>Hides the overlays without removing them.</summary>
    Task HideOverlaysAsync(CancellationToken cancellationToken = default);

    /// <summary>Removes the action annotations and stops drawing new ones.</summary>
    Task HideActionsAsync(CancellationToken cancellationToken = default);
}

/// <summary>A frame delivered by <see cref="ScreencastStartOptions.OnFrame"/>.</summary>
public sealed class ScreencastFrame
{
    /// <summary>JPEG-encoded frame.</summary>
    public byte[] Data { get; init; } = [];

    /// <summary>When the browser presented the frame, in milliseconds since the Unix epoch.</summary>
    public double Timestamp { get; init; }

    /// <summary>Width of the page viewport when the frame was captured.</summary>
    public int ViewportWidth { get; init; }

    /// <summary>Height of the page viewport when the frame was captured.</summary>
    public int ViewportHeight { get; init; }
}

/// <summary>Frame size for a screencast; the frame is scaled to keep the page's aspect ratio.</summary>
public sealed class ScreencastSize
{
    public int Width { get; set; }

    public int Height { get; set; }
}

/// <summary>Options for <see cref="IScreencast.StartAsync"/>.</summary>
public sealed class ScreencastStartOptions
{
    /// <summary>Frame rate of the video file written to <see cref="Path"/>. Defaults to 25.</summary>
    public int? Fps { get; set; }

    /// <summary>Receives each frame, in order.</summary>
    public Func<ScreencastFrame, Task>? OnFrame { get; set; }

    /// <summary>
    /// A video file to write: .webm (VP9) or .mp4 (H.264). Needs ffmpeg on the PATH, or at the path in the WEBWRIGHT_FFMPEG
    /// environment variable. Frames are written at <see cref="Fps"/>, so a slow page yields a shorter, not a slowed, video.
    /// </summary>
    public string? Path { get; set; }

    /// <summary>JPEG quality, from 0 to 100. Defaults to 80.</summary>
    public int? Quality { get; set; }

    /// <summary>The largest size of each frame. Defaults to the viewport.</summary>
    public ScreencastSize? Size { get; set; }
}

/// <summary>Options for <see cref="IScreencast.ShowOverlayAsync"/>.</summary>
public sealed class ScreencastShowOverlayOptions
{
    /// <summary>Removes the overlay after this many milliseconds.</summary>
    public double? Duration { get; set; }
}

/// <summary>Options for <see cref="IScreencast.ShowChapterAsync"/>.</summary>
public sealed class ScreencastShowChapterOptions
{
    /// <summary>Text shown under the title.</summary>
    public string? Description { get; set; }

    /// <summary>How long the chapter stays, in milliseconds. Defaults to 2000.</summary>
    public double? Duration { get; set; }
}

/// <summary>The pointer drawn for an action.</summary>
public enum ScreencastCursor
{
    /// <summary>No pointer.</summary>
    None,

    /// <summary>A dot at the point the action touches.</summary>
    Pointer,
}

/// <summary>Where an action's title sits relative to the element.</summary>
public enum AnnotatePosition
{
    TopLeft,
    Top,
    TopRight,
    BottomLeft,
    Bottom,
    BottomRight,
}

/// <summary>Extra CSS for each part of an action annotation.</summary>
public sealed class ScreencastActionStyle
{
    /// <summary>CSS added to the pointer.</summary>
    public string? Point { get; set; }

    /// <summary>CSS added to the outline of the element.</summary>
    public string? Highlight { get; set; }

    /// <summary>CSS added to the title.</summary>
    public string? Title { get; set; }
}

/// <summary>Options for <see cref="IScreencast.ShowActionsAsync"/>.</summary>
public sealed class ScreencastShowActionsOptions
{
    /// <summary>The pointer to draw. Defaults to <see cref="ScreencastCursor.Pointer"/>.</summary>
    public ScreencastCursor? Cursor { get; set; }

    /// <summary>How long each annotation stays, in milliseconds. Defaults to 500.</summary>
    public double? Duration { get; set; }

    /// <summary>Title font size in pixels. Defaults to 14.</summary>
    public int? FontSize { get; set; }

    /// <summary>Where the title sits. Defaults to <see cref="AnnotatePosition.TopLeft"/>.</summary>
    public AnnotatePosition? Position { get; set; }

    /// <summary>Extra CSS for the annotation parts.</summary>
    public ScreencastActionStyle? Style { get; set; }
}

/// <summary>
/// The screencast of a page. Frames come from the browser's screencast, which video recording and tracing also use; a
/// screencast started while another one runs shares the frames, and stopping one stops the browser's capture for both.
/// </summary>
public sealed class Screencast : IScreencast
{
    private static readonly TimeSpan DefaultChapter = TimeSpan.FromMilliseconds(2000);

    private readonly Page _page;
    private readonly object _sync = new();
    private Func<ScreencastFrame, Task>? _onFrame;
    private Task _delivery = Task.CompletedTask;
    private bool _startedCapture;
    private ScreencastShowActionsOptions? _actions;
    private bool _actionsHidden;
    private bool _overlaysHidden;
    private FfmpegVideoWriter? _video;

    internal Screencast(Page page) => _page = page;

    public async Task<IAsyncDisposable> StartAsync(ScreencastStartOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.OnFrame is null && options.Path is null)
        {
            throw new ArgumentException("Set OnFrame or Path to receive the frames.", nameof(options));
        }

        // Starting the encoder first means a missing ffmpeg or an unsupported extension fails before the capture starts.
        var video = options.Path is { } path ? FfmpegVideoWriter.Start(path, options.Fps ?? 25) : null;
        Func<ScreencastFrame, Task>? callback = video is null
            ? options.OnFrame
            : async frame =>
            {
                await video.WriteAsync(frame.Data).ConfigureAwait(false);
                if (options.OnFrame is { } handler)
                {
                    await handler(frame).ConfigureAwait(false);
                }
            };

        lock (_sync)
        {
            if (_onFrame is not null)
            {
                _ = video?.DisposeAsync();
                throw new WebwrightException("The screencast is already running.");
            }

            _onFrame = callback;
            _video = video;
        }

        _page.ScreencastFrameReceived += OnFrame;
        var size = options.Size is { } s ? new { maxWidth = s.Width, maxHeight = s.Height } : null;
        var parameters = new Dictionary<string, object?>
        {
            ["format"] = "jpeg",
            ["quality"] = options.Quality ?? 80,
        };
        if (size is not null)
        {
            parameters["maxWidth"] = size.maxWidth;
            parameters["maxHeight"] = size.maxHeight;
        }

        try
        {
            await _page.Session.SendAsync("Page.startScreencast", parameters, cancellationToken).ConfigureAwait(false);
            _startedCapture = true;
        }
        catch
        {
            _page.ScreencastFrameReceived -= OnFrame;
            FfmpegVideoWriter? failed;
            lock (_sync)
            {
                _onFrame = null;
                failed = _video;
                _video = null;
            }

            if (failed is not null)
            {
                await failed.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }

        return new Stopper(this);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        _page.ScreencastFrameReceived -= OnFrame;
        Task delivery;
        FfmpegVideoWriter? video;
        lock (_sync)
        {
            _onFrame = null;
            delivery = _delivery;
            video = _video;
            _video = null;
        }

        if (video is not null)
        {
            // Frames still queued must reach the file before it is finished.
            await delivery.ConfigureAwait(false);
            await video.CompleteAsync().ConfigureAwait(false);
        }

        if (_startedCapture)
        {
            _startedCapture = false;
            try
            {
                await _page.Session.SendAsync("Page.stopScreencast", null, cancellationToken).ConfigureAwait(false);
            }
            catch (WebwrightException)
            {
                // The page is closed.
            }
        }
    }

    public async Task<IAsyncDisposable> ShowOverlayAsync(string html, ScreencastShowOverlayOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(html);
        await InstallAsync(cancellationToken).ConfigureAwait(false);
        var id = await _page.EvaluateAsync<int>(
            "(args) => window.__webwrightScreencast.addOverlay(args.html, args.duration)",
            new { html, duration = options?.Duration },
            cancellationToken).ConfigureAwait(false);
        return new Remover(this, id);
    }

    public async Task ShowChapterAsync(string title, ScreencastShowChapterOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(title);
        var duration = TimeSpan.FromMilliseconds(options?.Duration ?? DefaultChapter.TotalMilliseconds);
        var description = options?.Description is { } text
            ? $"<p style=\"margin:0;font-size:20px;opacity:.85\">{WebUtility.HtmlEncode(text)}</p>"
            : string.Empty;
        var html = "<div style=\"position:fixed;inset:0;display:flex;align-items:center;justify-content:center;"
            + "background:rgba(0,0,0,.45);backdrop-filter:blur(6px);color:#fff;font-family:sans-serif;text-align:center\">"
            + $"<div><h1 style=\"margin:0 0 12px;font-size:48px\">{WebUtility.HtmlEncode(title)}</h1>{description}</div></div>";

        await InstallAsync(cancellationToken).ConfigureAwait(false);
        var id = await _page.EvaluateAsync<int>(
            "(args) => window.__webwrightScreencast.addOverlay(args.html, null)",
            new { html },
            cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Delay(duration, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await RemoveAsync(id).ConfigureAwait(false);
        }
    }

    public async Task<IAsyncDisposable> ShowActionsAsync(ScreencastShowActionsOptions? options = null, CancellationToken cancellationToken = default)
    {
        await InstallAsync(cancellationToken).ConfigureAwait(false);
        lock (_sync)
        {
            _actions = options ?? new ScreencastShowActionsOptions();
            _actionsHidden = false;
        }

        return new ActionStopper(this);
    }

    public async Task ShowOverlaysAsync(CancellationToken cancellationToken = default)
    {
        _overlaysHidden = false;
        await SetOverlaysVisibleAsync(true, cancellationToken).ConfigureAwait(false);
    }

    public async Task HideOverlaysAsync(CancellationToken cancellationToken = default)
    {
        _overlaysHidden = true;
        await SetOverlaysVisibleAsync(false, cancellationToken).ConfigureAwait(false);
    }

    public Task HideActionsAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            _actionsHidden = true;
            _actions = null;
        }

        return Task.CompletedTask;
    }

    /// <summary>Draws the annotation for an action on <paramref name="element"/>, when actions are being shown.</summary>
    internal async Task AnnotateActionAsync(ElementHandle element, string action, CancellationToken cancellationToken)
    {
        ScreencastShowActionsOptions? options;
        lock (_sync)
        {
            options = _actionsHidden ? null : _actions;
        }

        if (options is null)
        {
            return;
        }

        await element.Scope.EvaluateAsync<bool>(InstallScript, null, cancellationToken).ConfigureAwait(false);
        var style = options.Style;
        var annotation = new
        {
            title = action,
            cursor = (options.Cursor ?? ScreencastCursor.Pointer) == ScreencastCursor.Pointer,
            duration = options.Duration ?? 500,
            fontSize = options.FontSize ?? 14,
            position = (options.Position ?? AnnotatePosition.TopLeft).ToString(),
            point = style?.Point ?? string.Empty,
            highlight = style?.Highlight ?? string.Empty,
            titleStyle = style?.Title ?? string.Empty,
        };
        await element.Scope.CallFunctionAsync(
            element.ObjectId,
            "function(annotation) { const r = this.getBoundingClientRect(); window.__webwrightScreencast.annotate({ left: r.left, top: r.top, width: r.width, height: r.height }, annotation); return true; }",
            [annotation],
            returnByValue: true,
            cancellationToken).ConfigureAwait(false);
    }

    private void OnFrame(ScreencastFrame frame)
    {
        Func<ScreencastFrame, Task>? callback;
        lock (_sync)
        {
            callback = _onFrame;
            if (callback is null)
            {
                return;
            }

            // Frames are delivered one after another, in the order the browser produced them.
            _delivery = _delivery.ContinueWith(_ => callback(frame), TaskScheduler.Default).Unwrap();
        }
    }

    private async Task InstallAsync(CancellationToken cancellationToken) =>
        await _page.EvaluateAsync<bool>(InstallScript, null, cancellationToken).ConfigureAwait(false);

    private async Task RemoveAsync(int id)
    {
        try
        {
            await _page.EvaluateAsync<bool>("(id) => window.__webwrightScreencast?.removeOverlay(id) ?? false", id).ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The page is closed.
        }
    }

    private async Task SetOverlaysVisibleAsync(bool visible, CancellationToken cancellationToken)
    {
        await InstallAsync(cancellationToken).ConfigureAwait(false);
        await _page.EvaluateAsync<bool>("(visible) => { window.__webwrightScreencast.setOverlaysVisible(visible); return true; }", visible, cancellationToken)
            .ConfigureAwait(false);
    }

    private sealed class Stopper(Screencast owner) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(owner.StopAsync());
    }

    private sealed class ActionStopper(Screencast owner) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(owner.HideActionsAsync());
    }

    private sealed class Remover(Screencast owner, int id) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(owner.RemoveAsync(id));
    }

    /// <summary>Defines the overlay and annotation helpers in the frame; safe to run more than once.</summary>
    private const string InstallScript = """
(() => {
  if (window.__webwrightScreencast) return true;
  let root = null;
  let nextId = 1;
  let overlaysVisible = true;
  const ensureRoot = () => {
    if (!root || !root.isConnected) {
      root = document.createElement('div');
      root.id = '__webwright_screencast';
      root.style.cssText = 'position:fixed;inset:0;pointer-events:none;z-index:2147483647;';
      document.documentElement.appendChild(root);
    }
    return root;
  };
  const place = (position, box, label) => {
    const gap = 6;
    const left = { TopLeft: [box.left, box.top - gap, 'translate(0,-100%)'], Top: [box.left + box.width / 2, box.top - gap, 'translate(-50%,-100%)'],
      TopRight: [box.left + box.width, box.top - gap, 'translate(-100%,-100%)'], BottomLeft: [box.left, box.top + box.height + gap, ''],
      Bottom: [box.left + box.width / 2, box.top + box.height + gap, 'translate(-50%,0)'], BottomRight: [box.left + box.width, box.top + box.height + gap, 'translate(-100%,0)'] }[position] || [box.left, box.top - gap, 'translate(0,-100%)'];
    label.style.left = left[0] + 'px';
    label.style.top = left[1] + 'px';
    label.style.transform = left[2];
  };
  window.__webwrightScreencast = {
    addOverlay(html, duration) {
      const id = nextId++;
      const el = document.createElement('div');
      el.dataset.webwrightOverlay = String(id);
      el.style.cssText = 'position:fixed;inset:0;' + (overlaysVisible ? '' : 'display:none;');
      el.innerHTML = html;
      ensureRoot().appendChild(el);
      if (duration) setTimeout(() => el.remove(), duration);
      return id;
    },
    removeOverlay(id) {
      const el = ensureRoot().querySelector('[data-webwright-overlay="' + id + '"]');
      if (!el) return false;
      el.remove();
      return true;
    },
    setOverlaysVisible(visible) {
      overlaysVisible = visible;
      for (const el of ensureRoot().querySelectorAll('[data-webwright-overlay]')) el.style.display = visible ? '' : 'none';
    },
    annotate(box, annotation) {
      const duration = annotation.duration;
      const parts = [];
      const outline = document.createElement('div');
      outline.style.cssText = 'position:fixed;box-sizing:border-box;outline:3px solid rgba(255,64,64,.9);'
        + 'left:' + box.left + 'px;top:' + box.top + 'px;width:' + box.width + 'px;height:' + box.height + 'px;' + annotation.highlight;
      parts.push(outline);
      if (annotation.cursor) {
        const dot = document.createElement('div');
        dot.style.cssText = 'position:fixed;width:12px;height:12px;margin:-6px 0 0 -6px;border-radius:50%;background:rgba(255,64,64,.9);'
          + 'left:' + (box.left + box.width / 2) + 'px;top:' + (box.top + box.height / 2) + 'px;' + annotation.point;
        parts.push(dot);
      }
      const label = document.createElement('div');
      label.textContent = annotation.title;
      label.style.cssText = 'position:fixed;padding:2px 6px;background:rgba(0,0,0,.75);color:#fff;font:' + annotation.fontSize + 'px sans-serif;white-space:nowrap;' + annotation.titleStyle;
      place(annotation.position, box, label);
      parts.push(label);
      for (const part of parts) {
        part.style.pointerEvents = 'none';
        ensureRoot().appendChild(part);
      }
      setTimeout(() => { for (const part of parts) part.remove(); }, duration);
    },
  };
  return true;
})()
""";
}
