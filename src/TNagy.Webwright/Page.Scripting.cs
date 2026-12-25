using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>Init scripts, exposed functions, script and style tags, and file choosers.</summary>
public sealed partial class Page
{
    // Guarded by _emulation.
    private readonly List<InitScript> _initScripts = new();
    private readonly Dictionary<string, Binding> _bindings = new();
    private readonly HashSet<CdpSession> _bindingSessions = new();
    private EventHandler<FileChooser>? _fileChooser;
    private Task _interception = Task.CompletedTask;

    /// <summary>
    /// Raised when the page opens a file picker. While there are subscribers the picker is not shown; answer with
    /// <see cref="TNagy.Webwright.FileChooser.SetFilesAsync(string, CancellationToken)"/>.
    /// </summary>
    public event EventHandler<FileChooser>? FileChooser
    {
        add => ChangeFileChooser(value, subscribe: true);
        remove => ChangeFileChooser(value, subscribe: false);
    }

    private bool InterceptsFileChooser
    {
        get
        {
            lock (_emulation)
            {
                return _fileChooser is not null;
            }
        }
    }

    /// <summary>Waits for the next file picker. Call it before the action that opens the picker.</summary>
    public Task<FileChooser> WaitForFileChooserAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        FileChooserWaiter(null, timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and returns the file picker it opens.</summary>
    public Task<FileChooser> RunAndWaitForFileChooserAsync(Func<Task> action, double? timeout = null, CancellationToken cancellationToken = default) =>
        FileChooserWaiter(action, timeout, cancellationToken);

    private Task<FileChooser> FileChooserWaiter(Func<Task>? action, double? timeout, CancellationToken cancellationToken) =>
        EventWaiter.WaitEventAsync<FileChooser>(
            h => FileChooser += h,
            h => FileChooser -= h,
            action is null
                ? null
                : async () =>
                {
                    // Cross-site frames must know before the action clicks in one of them.
                    await _interception.ConfigureAwait(false);
                    await action().ConfigureAwait(false);
                },
            timeout ?? DefaultTimeout,
            "waiting for a file chooser",
            cancellationToken);

    private void ChangeFileChooser(EventHandler<FileChooser>? handler, bool subscribe)
    {
        lock (_emulation)
        {
            var had = _fileChooser is not null;
            _fileChooser = subscribe ? _fileChooser + handler : _fileChooser - handler;
            var enabled = _fileChooser is not null;
            if (had == enabled || IsClosed)
            {
                return;
            }

            _interception = BroadcastAsync(
                (session, _) => session.SendAsync("Page.setInterceptFileChooserDialog", new { enabled }), workers: false);
            _ = _interception.ContinueWith(static t => t.Exception, TaskScheduler.Default);
        }
    }

    /// <summary>The clock of the page's context, see <see cref="BrowserContext.Clock"/>.</summary>
    public Clock Clock => Context.Clock;

    /// <summary>The page's session and those of its cross-site frames.</summary>
    internal CdpSession[] ScriptSessions()
    {
        lock (_targets)
        {
            return [Session, .. _children.Values.Where(c => c.Worker is null).Select(c => c.Session)];
        }
    }

    // ----- Init scripts and exposed functions -----

    /// <summary>
    /// Runs <paramref name="script"/> in every document and frame this page loads from now on, before the page's own
    /// scripts. Popups are not affected; see <see cref="BrowserContext.AddInitScriptAsync(string, CancellationToken)"/>.
    /// </summary>
    public Task AddInitScriptAsync(string script, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        var added = new InitScript(script);
        lock (_emulation)
        {
            _initScripts.Add(added);
        }

        return InstallAsync(added, binding: false, cancellationToken);
    }

    /// <summary>Like <see cref="AddInitScriptAsync"/>, with the script read from a file.</summary>
    public async Task AddInitScriptPathAsync(string path, CancellationToken cancellationToken = default) =>
        await AddInitScriptAsync(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Adds a function <c>window[name]</c> that calls <paramref name="callback"/> and returns a promise of its result,
    /// in every frame of the page, now and after navigations. Arguments and results travel as JSON; the callback may
    /// be asynchronous.
    /// </summary>
    public Task ExposeFunctionAsync(string name, Delegate callback, CancellationToken cancellationToken = default) =>
        ExposeAsync(name, callback, hasSource: false, cancellationToken);

    /// <summary>
    /// Like <see cref="ExposeFunctionAsync"/>, for a callback whose first parameter is a <see cref="BindingSource"/>
    /// telling which frame called.
    /// </summary>
    public Task ExposeBindingAsync(string name, Delegate callback, CancellationToken cancellationToken = default) =>
        ExposeAsync(name, callback, hasSource: true, cancellationToken);

    private Task ExposeAsync(string name, Delegate callback, bool hasSource, CancellationToken cancellationToken)
    {
        var binding = CreateBinding(name, callback, hasSource);
        lock (_emulation)
        {
            if (Context.HasBinding(name) || !_bindings.TryAdd(name, binding))
            {
                throw new WebwrightException($"\"{name}\" is already exposed.");
            }
        }

        return InstallAsync(binding.Script, binding: true, cancellationToken);
    }

    internal static Binding CreateBinding(string name, Delegate callback, bool hasSource)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(callback);
        if (hasSource && callback.GetType().GetMethod("Invoke")!.GetParameters().FirstOrDefault()?.ParameterType != typeof(BindingSource))
        {
            throw new ArgumentException("The first parameter of a binding's callback must be a BindingSource.", nameof(callback));
        }

        return new Binding(name, callback, hasSource);
    }

    internal bool HasBinding(string name)
    {
        lock (_emulation)
        {
            return _bindings.ContainsKey(name);
        }
    }

    /// <summary>Registers a script added after the page was set up with each of its sessions.</summary>
    internal Task InstallAsync(InitScript script, bool binding, CancellationToken cancellationToken) =>
        BroadcastAsync(
            async (session, _) =>
            {
                var sent = new List<Task>();
                Register(session, script, binding, runImmediately: binding, (method, parameters) => sent.Add(session.SendAsync(method, parameters, cancellationToken)));
                await Task.WhenAll(sent).ConfigureAwait(false);
            },
            workers: false);

    // Sends without waiting, so that a paused target gets everything before it is resumed.
    private void Register(CdpSession session, InitScript script, bool binding, bool runImmediately, Action<string, object?> send)
    {
        if (!script.Claim(session))
        {
            return;
        }

        if (binding)
        {
            lock (_emulation)
            {
                if (_bindingSessions.Add(session))
                {
                    send("Runtime.addBinding", new { name = Binding.Channel });
                }
            }
        }

        send("Page.addScriptToEvaluateOnNewDocument", new { source = script.Source, runImmediately });
    }

    // Everything in force, for a new page or cross-site frame.
    private void ApplyScripts(CdpSession session, Action<string, object?> send)
    {
        var bindings = Context.Bindings();
        InitScript[] scripts;
        lock (_emulation)
        {
            bindings = [.. bindings, .. _bindings.Values];
            scripts = [.. Context.InitScripts(), .. _initScripts];
        }

        // Before the other scripts, so that they see the fake time.
        Context.Clock.Apply(session, send);

        foreach (var binding in bindings)
        {
            Register(session, binding.Script, binding: true, runImmediately: true, send);
        }

        foreach (var script in scripts)
        {
            Register(session, script, binding: false, runImmediately: true, send);
        }

        if (InterceptsFileChooser)
        {
            send("Page.setInterceptFileChooserDialog", new { enabled = true });
        }
    }

    private void OnBindingCalled(CdpSession session, JsonElement parameters)
    {
        if (parameters.GetProperty("name").GetString() != Binding.Channel)
        {
            return;
        }

        var contextId = parameters.GetProperty("executionContextId").GetInt32();
        Frame? frame;
        lock (_targets)
        {
            frame = _frames.Values.FirstOrDefault(f => f.Contexts.TryGetValue(session, out var id) && id == contextId);
        }

        var payload = parameters.GetProperty("payload").GetString()!;
        if (Context.Recorder is { } recorder)
        {
            Record(recorder, frame ?? MainFrame, payload);
        }

        _ = Task.Run(() => AnswerBindingAsync(session, contextId, frame, payload));
    }

    // Here, on the receive loop, rather than in a callback: the recorder needs the calls in order.
    private void Record(CodeRecorder recorder, Frame frame, string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.GetProperty("name").GetString() == CodeRecorder.BindingName)
            {
                recorder.OnEvent(this, frame, document.RootElement.GetProperty("args")[0]);
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            // Not a message of ours.
        }
    }

    private async Task AnswerBindingAsync(CdpSession session, int contextId, Frame? frame, string payload)
    {
        int id;
        string name;
        JsonElement[] arguments;
        try
        {
            using var document = JsonDocument.Parse(payload);
            id = document.RootElement.GetProperty("id").GetInt32();
            name = document.RootElement.GetProperty("name").GetString()!;
            arguments = document.RootElement.GetProperty("args").EnumerateArray().Select(a => a.Clone()).ToArray();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Not a message of ours: a page can call the channel with anything.
            return;
        }

        string outcome;
        try
        {
            Binding? binding;
            lock (_emulation)
            {
                _bindings.TryGetValue(name, out binding);
            }

            binding ??= Context.FindBinding(name) ?? throw new WebwrightException($"\"{name}\" is not exposed to this page.");
            var result = await binding.InvokeAsync(new BindingSource(Context, this, frame ?? MainFrame), arguments).ConfigureAwait(false);
            outcome = $"p.resolve({JsonSerializer.Serialize(result, Internal.Script.ValueOptions)})";
        }
        catch (Exception ex)
        {
            // Whatever the callback threw rejects the page's promise.
            outcome = $"p.reject(new Error({JsonSerializer.Serialize(ex.Message)}))";
        }

        var expression = $"(() => {{ const c = window.__webwright_calls, p = c && c.pending.get({id}); if (p) {{ c.pending.delete({id}); {outcome}; }} }})()";
        try
        {
            await session.SendAsync("Runtime.evaluate", new { expression, contextId }).ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The calling document is gone.
        }
    }

    private void OnFileChooserOpened(CdpSession session, JsonElement parameters)
    {
        if (!parameters.TryGetProperty("backendNodeId", out var node))
        {
            return;
        }

        var frameId = parameters.GetProperty("frameId").GetString()!;
        var multiple = parameters.GetProperty("mode").GetString() == "selectMultiple";
        var backendNodeId = node.GetInt32();
        _ = Task.Run(async () =>
        {
            try
            {
                var frame = FindFrame(frameId) ?? MainFrame;
                await session.SendAsync("DOM.enable").ConfigureAwait(false);
                var resolved = await session.SendAsync("DOM.resolveNode", new { backendNodeId }).ConfigureAwait(false);
                var element = new ElementHandle(frame, resolved.GetProperty("object").GetProperty("objectId").GetString()!);
                EventHandler<FileChooser>? handlers;
                lock (_emulation)
                {
                    handlers = _fileChooser;
                }

                EventWaiter.RaiseEvent(handlers, this, new FileChooser(this, element, multiple));
            }
            catch (WebwrightException)
            {
                // The page or frame is gone.
            }
        });
    }

    // ----- Script and style tags -----

    /// <inheritdoc cref="Frame.AddScriptTagAsync"/>
    public Task<ElementHandle> AddScriptTagAsync(ScriptTagOptions options, CancellationToken cancellationToken = default) =>
        MainFrame.AddScriptTagAsync(options, cancellationToken);

    /// <inheritdoc cref="Frame.AddStyleTagAsync"/>
    public Task<ElementHandle> AddStyleTagAsync(StyleTagOptions options, CancellationToken cancellationToken = default) =>
        MainFrame.AddStyleTagAsync(options, cancellationToken);

    // ----- File inputs -----

    /// <inheritdoc cref="Locator.SetInputFilesAsync(string, double?, CancellationToken)"/>
    public Task SetInputFilesAsync(string selector, string path, CancellationToken cancellationToken = default) =>
        Locator(selector).SetInputFilesAsync(path, null, cancellationToken);

    /// <inheritdoc cref="Locator.SetInputFilesAsync(string, double?, CancellationToken)"/>
    public Task SetInputFilesAsync(string selector, IEnumerable<string> paths, CancellationToken cancellationToken = default) =>
        Locator(selector).SetInputFilesAsync(paths, null, cancellationToken);

    /// <inheritdoc cref="Locator.SetInputFilesAsync(FilePayload, double?, CancellationToken)"/>
    public Task SetInputFilesAsync(string selector, FilePayload file, CancellationToken cancellationToken = default) =>
        Locator(selector).SetInputFilesAsync(file, null, cancellationToken);

    /// <inheritdoc cref="Locator.SetInputFilesAsync(FilePayload, double?, CancellationToken)"/>
    public Task SetInputFilesAsync(string selector, IEnumerable<FilePayload> files, CancellationToken cancellationToken = default) =>
        Locator(selector).SetInputFilesAsync(files, null, cancellationToken);
}
