using System.Text.Json;
using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>Frames, the protocol sessions of cross-site frames, and dedicated workers.</summary>
public sealed partial class Page
{
    // Guards the frame tree, the child sessions and the workers.
    private readonly object _targets = new();
    private readonly Dictionary<string, Frame> _frames = new();
    private readonly Dictionary<string, ChildTarget> _children = new();

    /// <summary>Raised when an iframe is added to the page.</summary>
    public event EventHandler<Frame>? FrameAttached;

    /// <summary>Raised when a frame, the main one included, navigates to another document.</summary>
    public event EventHandler<Frame>? FrameNavigated;

    /// <summary>Raised when an iframe is removed from the page.</summary>
    public event EventHandler<Frame>? FrameDetached;

    /// <summary>Raised when the page starts a dedicated web worker. Handlers run before the worker's script.</summary>
    public event EventHandler<Worker>? Worker;

    /// <summary>The top frame, holding the page's document.</summary>
    public Frame MainFrame
    {
        get
        {
            var id = MainFrameId() ?? throw new WebwrightException("The page has no main frame yet.");
            lock (_targets)
            {
                return GetOrAddFrame(id, Session);
            }
        }
    }

    /// <summary>The main frame followed by its descendants.</summary>
    public IReadOnlyList<Frame> Frames
    {
        get
        {
            var main = MainFrame;
            lock (_targets)
            {
                var result = new List<Frame> { main };
                for (var i = 0; i < result.Count; i++)
                {
                    result.AddRange(_frames.Values.Where(f => f.ParentFrame == result[i]));
                }

                return result;
            }
        }
    }

    /// <summary>The dedicated workers of the page that are running.</summary>
    public IReadOnlyList<Worker> Workers
    {
        get
        {
            lock (_targets)
            {
                return _children.Values.Where(c => c.Worker is not null).Select(c => c.Worker!).ToArray();
            }
        }
    }

    /// <summary>The first frame with this name attribute, or null.</summary>
    public Frame? FrameByName(string name) => Frames.FirstOrDefault(f => f.Name == name);

    /// <summary>The first frame with exactly this URL, or null.</summary>
    public Frame? FrameByUrl(string url) => Frames.FirstOrDefault(f => f.Url == url);

    /// <summary>The first frame whose URL matches, or null.</summary>
    public Frame? FrameByUrl(Regex url) => Frames.FirstOrDefault(f => url.IsMatch(f.Url));

    /// <summary>The first frame whose URL matches, or null.</summary>
    public Frame? FrameByUrl(Func<string, bool> predicate) => Frames.FirstOrDefault(f => predicate(f.Url));

    /// <summary>Enters an iframe: <c>page.FrameLocator("#payment").GetByLabel("Card")</c>.</summary>
    public FrameLocator FrameLocator(string selector) => Locator(selector).ContentFrame;

    /// <summary>Waits for the next worker. Call it before the action that starts the worker.</summary>
    public Task<Worker> WaitForWorkerAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        WorkerWaiter(null, timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and returns the worker it starts.</summary>
    public Task<Worker> RunAndWaitForWorkerAsync(Func<Task> action, double? timeout = null, CancellationToken cancellationToken = default) =>
        WorkerWaiter(action, timeout, cancellationToken);

    private Task<Worker> WorkerWaiter(Func<Task>? action, double? timeout, CancellationToken cancellationToken) =>
        EventWaiter.WaitEventAsync<Worker>(
            h => Worker += h, h => Worker -= h, action, timeout ?? DefaultTimeout, "waiting for a worker", cancellationToken);

    internal IReadOnlyList<Frame> ChildFramesOf(Frame parent)
    {
        lock (_targets)
        {
            return _frames.Values.Where(f => f.ParentFrame == parent).ToArray();
        }
    }

    internal int? ContextIdOf(Frame frame)
    {
        lock (_targets)
        {
            return frame.Contexts.TryGetValue(frame.Session, out var id) ? id : null;
        }
    }

    /// <summary>The frame shown by an iframe element, or null while the browser has not reported it.</summary>
    internal async Task<Frame?> ContentFrameAsync(Frame parent, string objectId, CancellationToken cancellationToken)
    {
        var session = parent.Session;
        await session.SendAsync("DOM.enable", null, cancellationToken).ConfigureAwait(false);
        var node = (await session.SendAsync("DOM.describeNode", new { objectId }, cancellationToken).ConfigureAwait(false)).GetProperty("node");
        var name = node.GetProperty("nodeName").GetString();
        if (name is not ("IFRAME" or "FRAME" or "OBJECT") || !node.TryGetProperty("frameId", out var frameId))
        {
            throw new WebwrightException($"Cannot enter a <{name?.ToLowerInvariant()}> element: it is not an iframe.");
        }

        lock (_targets)
        {
            return _frames.GetValueOrDefault(frameId.GetString()!);
        }
    }

    internal Frame? FindFrame(string id)
    {
        lock (_targets)
        {
            return _frames.GetValueOrDefault(id);
        }
    }

    // Callers hold _targets.
    private Frame GetOrAddFrame(string id, CdpSession session)
    {
        if (!_frames.TryGetValue(id, out var frame))
        {
            _frames[id] = frame = new Frame(this, id, session);
        }

        return frame;
    }

    /// <summary>Keeps the frame tree and execution contexts up to date from the events of one session.</summary>
    private void OnFrameEvent(CdpSession session, string method, JsonElement parameters)
    {
        switch (method)
        {
            case "Page.frameAttached":
            {
                Frame frame;
                lock (_targets)
                {
                    frame = GetOrAddFrame(parameters.GetProperty("frameId").GetString()!, session);
                    frame.ParentFrame = GetOrAddFrame(parameters.GetProperty("parentFrameId").GetString()!, session);
                    frame.IsDetached = false;
                }

                PostFrame(FrameAttached, frame, (c, f) => c.RaiseFrameAttached(f));
                break;
            }

            case "Page.frameNavigated":
            {
                var info = parameters.GetProperty("frame");
                var removed = new List<Frame>();
                Frame frame;
                lock (_targets)
                {
                    frame = ApplyFrameInfo(session, info, removed);
                }

                removed.ForEach(f => PostFrame(FrameDetached, f, (c, x) => c.RaiseFrameDetached(x)));
                PostFrame(FrameNavigated, frame, (c, f) => c.RaiseFrameNavigated(f));
                break;
            }

            case "Page.navigatedWithinDocument":
                lock (_targets)
                {
                    if (_frames.TryGetValue(parameters.GetProperty("frameId").GetString()!, out var navigated))
                    {
                        navigated.Url = parameters.GetProperty("url").GetString() ?? navigated.Url;
                    }
                }

                break;

            case "Page.frameDetached":
            {
                // "swap" means the frame moves to another process; it stays part of the page.
                if (parameters.TryGetProperty("reason", out var reason) && reason.GetString() == "swap")
                {
                    break;
                }

                var removed = new List<Frame>();
                lock (_targets)
                {
                    if (_frames.TryGetValue(parameters.GetProperty("frameId").GetString()!, out var frame))
                    {
                        RemoveFrame(frame, removed);
                    }
                }

                removed.ForEach(f => PostFrame(FrameDetached, f, (c, x) => c.RaiseFrameDetached(x)));
                break;
            }

            case "Runtime.executionContextCreated":
            {
                var context = parameters.GetProperty("context");
                if (context.TryGetProperty("auxData", out var aux)
                    && aux.TryGetProperty("isDefault", out var isDefault) && isDefault.GetBoolean()
                    && aux.TryGetProperty("frameId", out var frameId))
                {
                    lock (_targets)
                    {
                        GetOrAddFrame(frameId.GetString()!, session).Contexts[session] = context.GetProperty("id").GetInt32();
                    }
                }

                break;
            }

            case "Runtime.executionContextDestroyed":
            {
                var id = parameters.GetProperty("executionContextId").GetInt32();
                lock (_targets)
                {
                    foreach (var frame in _frames.Values)
                    {
                        if (frame.Contexts.TryGetValue(session, out var current) && current == id)
                        {
                            frame.Contexts.Remove(session);
                        }
                    }
                }

                break;
            }

            case "Runtime.executionContextsCleared":
                lock (_targets)
                {
                    foreach (var frame in _frames.Values)
                    {
                        frame.Contexts.Remove(session);
                    }
                }

                break;
        }
    }

    // Callers hold _targets.
    private Frame ApplyFrameInfo(CdpSession session, JsonElement info, List<Frame> removed)
    {
        var frame = GetOrAddFrame(info.GetProperty("id").GetString()!, session);
        if (info.TryGetProperty("parentId", out var parentId))
        {
            frame.ParentFrame = GetOrAddFrame(parentId.GetString()!, session);
        }

        var loaderId = info.TryGetProperty("loaderId", out var loader) ? loader.GetString() : null;
        if (frame.LoaderId is not null && frame.LoaderId != loaderId)
        {
            // A new document: the frames of the old one are gone.
            foreach (var child in _frames.Values.Where(f => f.ParentFrame == frame).ToArray())
            {
                RemoveFrame(child, removed);
            }
        }

        if (info.TryGetProperty("securityOrigin", out var origin))
        {
            Context.AddStorageOrigin(origin.GetString());
        }

        frame.LoaderId = loaderId;
        frame.Name = info.TryGetProperty("name", out var name) ? name.GetString() ?? string.Empty : string.Empty;
        frame.Url = (info.GetProperty("url").GetString() ?? string.Empty)
            + (info.TryGetProperty("urlFragment", out var fragment) ? fragment.GetString() : null);
        return frame;
    }

    // Callers hold _targets.
    private void RemoveFrame(Frame frame, List<Frame> removed)
    {
        foreach (var child in _frames.Values.Where(f => f.ParentFrame == frame).ToArray())
        {
            RemoveFrame(child, removed);
        }

        _frames.Remove(frame.Id);
        frame.IsDetached = true;
        removed.Add(frame);
    }

    private void AddFrameTree(CdpSession session, JsonElement tree)
    {
        lock (_targets)
        {
            var frame = ApplyFrameInfo(session, tree.GetProperty("frame"), new List<Frame>());
            frame.Session = session;
        }

        if (tree.TryGetProperty("childFrames", out var children))
        {
            foreach (var child in children.EnumerateArray())
            {
                AddFrameTree(session, child);
            }
        }
    }

    // ----- Child targets: cross-site frames and workers -----

    private static readonly object AutoAttach = new { autoAttach = true, waitForDebuggerOnStart = true, flatten = true };

    private void OnAttachedToTarget(CdpSession parent, JsonElement parameters)
    {
        var sessionId = parameters.GetProperty("sessionId").GetString()!;
        var info = parameters.GetProperty("targetInfo");
        var type = info.GetProperty("type").GetString();
        var session = new CdpSession(parent.Connection, sessionId);
        var child = new ChildTarget(session, parent);

        if (type == "iframe")
        {
            lock (_targets)
            {
                var frame = GetOrAddFrame(info.GetProperty("targetId").GetString()!, session);
                frame.Session = session;
                child.Frame = frame;
                _children[sessionId] = child;
            }

            session.EventReceived += (method, p) => OnChildFrameEvent(session, method, p);
            // Before anything is sent, so the frame's first requests are seen.
            var network = Network.AttachAsync(session, interceptable: true);
            _ = InitializeFrameSessionAsync(session, network);
        }
        else if (type == "worker")
        {
            var worker = new Worker(session, info.GetProperty("url").GetString() ?? string.Empty, () => DefaultTimeout);
            child.Worker = worker;
            lock (_targets)
            {
                _children[sessionId] = child;
            }

            session.EventReceived += (method, p) => OnWorkerSessionEvent(session, method, p);
            _ = InitializeWorkerAsync(worker);
        }
        else
        {
            _ = ResumeAndDetachAsync(parent, session);
        }
    }

    private static async Task ResumeAndDetachAsync(CdpSession parent, CdpSession session)
    {
        try
        {
            await session.SendAsync("Runtime.runIfWaitingForDebugger").ConfigureAwait(false);
            await parent.SendAsync("Target.detachFromTarget", new { sessionId = session.SessionId }).ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The target is already gone.
        }
        finally
        {
            session.Dispose();
        }
    }

    private async Task InitializeFrameSessionAsync(CdpSession session, Task network)
    {
        try
        {
            // Sent without awaiting in between: the frame stays paused until the last command.
            var setup = new List<Task>
            {
                network,
                session.SendAsync("Page.enable"),
                session.SendAsync("Page.setLifecycleEventsEnabled", new { enabled = true }),
                session.SendAsync("Runtime.enable"),
                session.SendAsync("Page.addScriptToEvaluateOnNewDocument", new { source = PageScript.Source, runImmediately = true }),
                session.SendAsync("Target.setAutoAttach", AutoAttach),
            };
            setup.AddRange(ApplyEmulation(session, TargetKind.Frame, CancellationToken.None));

            // The frame has no content yet; its documents arrive as events once it runs.
            setup.Add(session.SendAsync("Runtime.runIfWaitingForDebugger"));
            await Task.WhenAll(setup).ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The frame went away while it was being set up.
        }
    }

    private async Task InitializeWorkerAsync(Worker worker)
    {
        try
        {
            var setup = new List<Task>
            {
                worker.Session.SendAsync("Runtime.enable"),
                Network.AttachAsync(worker.Session, interceptable: false),
            };
            setup.AddRange(ApplyEmulation(worker.Session, TargetKind.Worker, CancellationToken.None));
            var enable = Task.WhenAll(setup);

            // Handlers subscribe to the worker's events here, before its script runs.
            EventWaiter.RaiseEvent(Worker, this, worker);
            var resume = worker.Session.SendAsync("Runtime.runIfWaitingForDebugger");
            await Task.WhenAll(enable, resume).ConfigureAwait(false);

            // Nested workers. Not every Chrome version supports this on a worker session.
            await worker.Session.SendAsync("Target.setAutoAttach", AutoAttach).ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The worker ended while it was being set up.
        }
    }

    private void OnChildFrameEvent(CdpSession session, string method, JsonElement parameters)
    {
        OnFrameEvent(session, method, parameters);
        OnScriptEvent(session, method, parameters);
        if (method == "Page.lifecycleEvent")
        {
            // A frame in its own session reports its own lifecycle; it is never the main frame.
            OnLifecycle(
                parameters.GetProperty("loaderId").GetString() ?? string.Empty,
                parameters.GetProperty("name").GetString() ?? string.Empty,
                mainFrame: false);
        }
    }

    private void OnWorkerSessionEvent(CdpSession session, string method, JsonElement parameters)
    {
        if (method is "Target.attachedToTarget")
        {
            OnAttachedToTarget(session, parameters);
        }
        else if (method is "Target.detachedFromTarget")
        {
            OnDetachedFromTarget(parameters);
        }
        else if (method == "Runtime.consoleAPICalled" && Console is { } handler)
        {
            var worker = Workers.FirstOrDefault(w => ReferenceEquals(w.Session, session));
            var message = ParseConsoleMessage(parameters, this, session, null, worker);
            _events.Post(() => handler(this, message));
        }
    }

    private void OnDetachedFromTarget(JsonElement parameters)
    {
        RemoveChild(parameters.GetProperty("sessionId").GetString()!);
    }

    private void RemoveChild(string sessionId)
    {
        ChildTarget? child;
        string[] nested;
        lock (_targets)
        {
            if (!_children.Remove(sessionId, out child))
            {
                return;
            }

            nested = _children.Where(c => c.Value.Parent == child.Session).Select(c => c.Key).ToArray();
            if (child.Frame is { } frame && frame.Session == child.Session)
            {
                // Removed, or moved back into its parent's process.
                frame.Session = frame.ParentFrame?.Session ?? Session;
            }

            foreach (var known in _frames.Values)
            {
                known.Contexts.Remove(child.Session);
            }
        }

        foreach (var id in nested)
        {
            RemoveChild(id);
        }

        Network.Detach(child.Session);

        if (child.Worker is { } worker)
        {
            worker.MarkClosed();
        }
        else
        {
            // A CdpException, so that locators retry in the frame's new process.
            child.Session.Abort(method => new CdpException(method, "the frame was detached"));
            child.Session.Dispose();
        }
    }

    private void CloseChildTargets()
    {
        string[] ids;
        lock (_targets)
        {
            ids = _children.Keys.ToArray();
        }

        foreach (var id in ids)
        {
            RemoveChild(id);
        }
    }

    private void PostFrame(EventHandler<Frame>? handler, Frame frame, Action<BrowserContext, Frame> contextRaise)
    {
        Post(handler, frame);
        var context = Context;
        _events.Post(() => contextRaise(context, frame));
    }

    private void Post<T>(Action<T>? handler, T value)
    {
        if (handler is not null)
        {
            _events.Post(() => handler(value));
        }
    }

    private void Post<T>(EventHandler<T>? handler, T value)
    {
        if (handler is not null)
        {
            _events.Post(() => handler(this, value));
        }
    }

    private sealed class ChildTarget(CdpSession session, CdpSession parent)
    {
        public CdpSession Session { get; } = session;

        public CdpSession Parent { get; } = parent;

        public Frame? Frame { get; set; }

        public Worker? Worker { get; set; }
    }
}
