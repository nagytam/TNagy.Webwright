using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Options for <see cref="ContextTracing.StartAsync"/>.</summary>
public sealed class ContextTracingOptions
{
    /// <summary>Shown as the heading of the viewer.</summary>
    public string? Title { get; set; }

    /// <summary>Keep the frames of the pages' screencasts (shared with video recording).</summary>
    public bool Screenshots { get; set; } = true;

    /// <summary>Keep a static copy of the main frame's DOM after every action.</summary>
    public bool Snapshots { get; set; } = true;
}

/// <summary>
/// Records what a context's pages do (actions, assertions, network, console, page errors, screenshots and DOM
/// snapshots) into one HTML file that is its own viewer: open it in any browser, no server needed. The format is
/// TNagy.Webwright's own; it is not a Playwright trace.zip. For raw Chrome traces see <see cref="Page.Tracing"/>.
/// <para>
/// A trace is sensitive: it holds page content, screenshots, URLs, console messages and request and response
/// headers, cookies and Authorization included. Values filled into password fields are not recorded, and request
/// and response bodies are not recorded, but a page that shows or logs a secret puts it in the trace.
/// </para>
/// </summary>
public sealed class ContextTracing
{
    private readonly BrowserContext _context;
    private TraceSession? _session;
    private EventHandler<Request>? _requestHandler;

    internal ContextTracing(BrowserContext context) => _context = context;

    public bool IsRecording => _session is not null;

    internal TraceSession? Session => _session;

    public async Task StartAsync(ContextTracingOptions? options = null, CancellationToken cancellationToken = default)
    {
        var session = new TraceSession(options ?? new ContextTracingOptions());
        if (Interlocked.CompareExchange(ref _session, session, null) is not null)
        {
            throw new WebwrightException("Tracing is already in progress.");
        }

        _requestHandler = (_, request) => session.OnRequest(request);
        _context.Request += _requestHandler;
        await Task.WhenAll(_context.Pages.Select(page => AttachAsync(page, session, cancellationToken))).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts a group of the operations that follow in the trace, until <see cref="GroupEndAsync"/> ends it. Groups
    /// nest. The group is shown as one entry, named after <paramref name="name"/>.
    /// </summary>
    public Task<IAsyncDisposable> GroupAsync(string name, TracingGroupOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var session = _session ?? throw new WebwrightException("Tracing has not been started.");
        var group = session.BeginGroup(name, options?.Location?.ToString());
        return Task.FromResult<IAsyncDisposable>(new GroupScope(session, group));
    }

    /// <summary>Ends the innermost group started with <see cref="GroupAsync"/>.</summary>
    public Task GroupEndAsync(CancellationToken cancellationToken = default)
    {
        var session = _session ?? throw new WebwrightException("Tracing has not been started.");
        session.EndGroup();
        return Task.CompletedTask;
    }

    /// <summary>Stops recording and writes the trace to <paramref name="path"/> (an .html file), or discards it when null.</summary>
    public async Task StopAsync(string? path = null, CancellationToken cancellationToken = default)
    {
        var session = Interlocked.Exchange(ref _session, null)
            ?? throw new WebwrightException("Tracing has not been started.");
        _context.Request -= _requestHandler;
        _requestHandler = null;
        foreach (var page in _context.Pages)
        {
            if (path is not null && session.Options.Screenshots)
            {
                await session.CaptureAsync(page, cancellationToken).ConfigureAwait(false);
            }

            await page.StopTraceScreencastAsync().ConfigureAwait(false);
        }

        if (path is null)
        {
            return;
        }

        var full = Path.GetFullPath(_context.Browser.Paths.ResolveTrace(path));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, TraceViewer.Render(session.ToDocument()), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts recording a chunk. Here a chunk is one whole recording, so this is <see cref="StartAsync"/>, and it
    /// throws while a recording is in progress.
    /// </summary>
    public Task StartChunkAsync(ContextTracingOptions? options = null, CancellationToken cancellationToken = default) =>
        StartAsync(options, cancellationToken);

    /// <summary>Stops the chunk and writes it to <paramref name="path"/>, or discards it when null. See <see cref="StopAsync"/>.</summary>
    public Task StopChunkAsync(string? path = null, CancellationToken cancellationToken = default) =>
        StopAsync(path, cancellationToken);

    /// <summary>Records the network of the context to a HAR file until <see cref="StopHarAsync"/>.</summary>
    public Task StartHarAsync(string path, HarRecordOptions? options = null, CancellationToken cancellationToken = default)
    {
        _context.StartHar(path, options);
        return Task.CompletedTask;
    }

    /// <summary>Stops recording the HAR and writes the file.</summary>
    public Task StopHarAsync(CancellationToken cancellationToken = default) => _context.StopHarAsync(cancellationToken);

    internal async Task AttachAsync(Page page, TraceSession session, CancellationToken cancellationToken = default)
    {
        session.PageName(page);
        if (!session.Options.Screenshots)
        {
            return;
        }

        try
        {
            await page.StartTraceScreencastAsync(cancellationToken).ConfigureAwait(false);

            // The screencast only reports changes: start with what is there.
            await session.CaptureAsync(page, cancellationToken).ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The page closed while it was being attached.
        }
    }
}

/// <summary>One recording in progress.</summary>
internal sealed class TraceSession(ContextTracingOptions options)
{
    private readonly Stack<TraceAction> _groups = new();

    private const int MaxFrames = 1500;
    private const int MaxNetwork = 5000;
    private const int MaxConsole = 5000;
    private const int MaxSnapshotLength = 1_000_000;
    private const int MaxSnapshotsLength = 30_000_000;

    private readonly object _sync = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private readonly List<TraceAction> _actions = new();
    private readonly List<TraceFrame> _frames = new();
    private readonly List<Request> _requests = new();
    private readonly List<object> _console = new();
    private readonly List<string> _snapshots = new();
    private readonly Dictionary<string, int> _snapshotIndex = new();
    private readonly ConcurrentDictionary<Page, string> _pages = new();
    private int _snapshotsLength;
    private int _pageCount;

    public ContextTracingOptions Options { get; } = options;

    private double Now => _clock.Elapsed.TotalMilliseconds;

    public string PageName(Page page) => _pages.GetOrAdd(page, _ => "page" + Interlocked.Increment(ref _pageCount));

    public void OnRequest(Request request)
    {
        lock (_sync)
        {
            if (_requests.Count < MaxNetwork)
            {
                _requests.Add(request);
            }
        }
    }

    public void OnConsole(Page page, string type, string text)
    {
        var entry = new { time = Now, page = PageName(page), type, text = text.Length > 10_000 ? text[..10_000] : text };
        lock (_sync)
        {
            if (_console.Count < MaxConsole)
            {
                _console.Add(entry);
            }
        }
    }

    public void OnFrame(Page page, string data)
    {
        var frame = new TraceFrame(Now, PageName(page), data);
        lock (_sync)
        {
            // Of frames closer than 50 ms the latest is enough.
            var count = _frames.Count;
            if (count >= 2 && _frames[count - 1].Page == frame.Page && _frames[count - 2].Page == frame.Page
                && frame.Time - _frames[count - 2].Time < 50)
            {
                _frames[count - 1] = frame;
                return;
            }

            if (count == MaxFrames)
            {
                _frames.RemoveAt(0);
            }

            _frames.Add(frame);
        }
    }

    public async Task CaptureAsync(Page page, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var shot = await page.Session.SendAsync("Page.captureScreenshot", new { format = "jpeg", quality = 60 }, timeout.Token).ConfigureAwait(false);
            OnFrame(page, shot.GetProperty("data").GetString()!);
        }
        catch (Exception ex) when (ex is WebwrightException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // The page is closed or busy; the trace goes without this frame.
        }
    }

    /// <summary>Opens a group: the operations that follow belong to it until it is ended.</summary>
    public TraceAction BeginGroup(string name, string? location)
    {
        var group = new TraceAction { Name = "group", Target = name, Value = location, Start = Now };
        lock (_sync)
        {
            _actions.Add(group);
            _groups.Push(group);
        }

        return group;
    }

    /// <summary>Ends the innermost open group.</summary>
    public void EndGroup()
    {
        lock (_sync)
        {
            if (_groups.Count == 0)
            {
                throw new WebwrightException("No trace group is open.");
            }

            _groups.Pop().End = Now;
        }
    }

    /// <summary>Ends <paramref name="group"/> and any group opened inside it, if it is still open.</summary>
    public void CloseGroup(TraceAction group)
    {
        lock (_sync)
        {
            if (!_groups.Contains(group))
            {
                return;
            }

            while (_groups.Pop() is var top)
            {
                top.End = Now;
                if (ReferenceEquals(top, group))
                {
                    break;
                }
            }
        }
    }

    public TraceAction Begin(Page page, string name, string target, string? value)
    {
        var action = new TraceAction { Name = name, Target = target, Value = value, Page = PageName(page), Start = Now };
        lock (_sync)
        {
            _actions.Add(action);
        }

        return action;
    }

    public async Task EndAsync(Page page, TraceAction action)
    {
        action.End = Now;
        if (!Options.Snapshots || page.IsClosed)
        {
            return;
        }

        try
        {
            // An open dialog blocks evaluation; do not hold the test up for it.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var remote = await page.EvaluateRemoteAsync(TraceViewer.SnapshotScript, returnByValue: true, timeout.Token).ConfigureAwait(false);
            if (Json.ValueOf<string>(remote) is { Length: <= MaxSnapshotLength } html)
            {
                lock (_sync)
                {
                    if (!_snapshotIndex.TryGetValue(html, out var index) && _snapshotsLength + html.Length <= MaxSnapshotsLength)
                    {
                        _snapshotsLength += html.Length;
                        _snapshotIndex[html] = index = _snapshots.Count;
                        _snapshots.Add(html);
                    }

                    action.Snapshot = _snapshotIndex.ContainsKey(html) ? index : null;
                }
            }
        }
        catch (Exception ex) when (ex is WebwrightException or OperationCanceledException)
        {
            // Navigating, closed or blocked: no snapshot.
        }
    }

    public object ToDocument()
    {
        lock (_sync)
        {
            var origin = _startedAt.ToUnixTimeMilliseconds() / 1000.0;
            return new
            {
                title = Options.Title ?? "TNagy.Webwright trace",
                startedAt = _startedAt.ToString("u"),
                duration = Now,
                actions = _actions.ToArray(),
                frames = _frames.ToArray(),
                snapshots = _snapshots.ToArray(),
                console = _console.ToArray(),
                network = _requests.Select(r => new
                {
                    time = (r.WallTime - origin) * 1000,
                    page = r.Page is { } page ? PageName(page) : "service worker",
                    method = r.Method,
                    url = r.Url,
                    type = r.ResourceType,
                    status = r.Response?.Status,
                    failure = r.Failure,
                    duration = r.EndTimestamp > 0 ? (r.EndTimestamp - r.Timestamp) * 1000 : (double?)null,
                    requestHeaders = r.CurrentHeaders,
                    responseHeaders = r.Response?.CurrentHeaders,
                }).ToArray(),
            };
        }
    }
}

internal sealed record TraceFrame(double Time, string Page, string Data);

/// <summary>One action or assertion of a trace.</summary>
internal sealed class TraceAction
{
    public string Name { get; set; } = string.Empty;

    public string Target { get; set; } = string.Empty;

    public string? Value { get; set; }

    public string Page { get; set; } = string.Empty;

    public double Start { get; set; }

    public double End { get; set; }

    public string? Error { get; set; }

    public int? Snapshot { get; set; }
}

/// <summary>Records an operation when the page's context is tracing.</summary>
internal static class Traced
{
    public static async Task<T> RunAsync<T>(Page page, string name, string target, string? value, Func<Task<T>> body)
    {
        if (page.Context.Tracing.Session is not { } session)
        {
            return await body().ConfigureAwait(false);
        }

        var action = session.Begin(page, name, target, value);
        try
        {
            return await body().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            action.Error = ex.Message;
            throw;
        }
        finally
        {
            await session.EndAsync(page, action).ConfigureAwait(false);
        }
    }

    public static Task RunAsync(Page page, string name, string target, string? value, Func<Task> body) =>
        RunAsync(page, name, target, value, async () =>
        {
            await body().ConfigureAwait(false);
            return true;
        });
}

/// <summary>Where a trace group was opened in the code.</summary>
public sealed class Location
{
    public string? File { get; set; }

    public int? Line { get; set; }

    public int? Column { get; set; }

    public override string ToString() => $"{File}:{Line ?? 0}:{Column ?? 0}";
}

/// <summary>Options for <see cref="ContextTracing.GroupAsync"/>.</summary>
public sealed class TracingGroupOptions
{
    /// <summary>Shown for the group in the trace. Not filled in automatically.</summary>
    public Location? Location { get; set; }
}

/// <summary>Ends a group when disposed, if it is still open.</summary>
internal sealed class GroupScope(TraceSession session, TraceAction group) : IAsyncDisposable
{
    public ValueTask DisposeAsync()
    {
        session.CloseGroup(group);
        return ValueTask.CompletedTask;
    }
}
