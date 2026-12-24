using System.Diagnostics;
using System.Text;
using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>
/// Writes C# from what a user does in the context's pages: navigations, clicks, typing, selections, checks, Enter
/// and Escape. Use a headed browser. Get one from <see cref="BrowserContext.StartRecordingAsync"/>.
/// <para>
/// What is typed into password (and one-time code and card) fields is never sent out of the page; the code reads
/// an environment variable instead. Everything else is written as typed, so look through the code before sharing it.
/// Not recorded: input that a page script makes up, drag and drop, dialogs and hover.
/// </para>
/// </summary>
public sealed class CodeRecorder
{
    internal const string BindingName = "__webwright_record";

    // Reports trusted user events, with the locator computed while the element is still as the user saw it.
    internal const string Script = """
(() => {
  if (window.__webwright_recording) return;
  window.__webwright_recording = true;
  const cache = new WeakMap();
  const locate = (el) => {
    // Kept while a field is typed into, whose attributes may follow its value.
    let steps = cache.get(el);
    if (!steps) cache.set(el, steps = window.__webwright.generate(el));
    return steps;
  };
  const send = (data) => {
    if (window.__webwright_picking || !window.__webwright_record) return;
    window.__webwright_record(data);
  };
  const report = (kind, el, more) => send({ kind, steps: JSON.stringify(locate(el)), ...more });
  const textInput = (el) => el.tagName === 'TEXTAREA' || el.isContentEditable ||
    (el.tagName === 'INPUT' && !['checkbox', 'radio', 'button', 'submit', 'reset', 'image', 'file', 'range', 'color'].includes(el.type));
  const toggle = (el) => el && el.tagName === 'INPUT' && (el.type === 'checkbox' || el.type === 'radio');
  const on = (type, handler) => window.addEventListener(type, (event) => {
    if (!event.isTrusted || !window.__webwright) return;
    const el = event.composedPath()[0];
    if (el && el.nodeType === Node.ELEMENT_NODE) handler(event, el);
  }, true);

  on('focusin', (event, el) => { window.__webwright.isSecret(el); cache.delete(el); });
  on('click', (event, el) => {
    // Clicks made by the keyboard are recorded as the key press.
    if (event.detail !== 1) return;
    const target = window.__webwright.actionTarget(el);
    if (toggle(target) || textInput(target) || target.tagName === 'SELECT' || target.tagName === 'OPTION') return;
    if (target.tagName === 'INPUT' && target.type === 'file') return;
    if (target.tagName === 'LABEL' && target.control && (toggle(target.control) || textInput(target.control) || target.control.tagName === 'SELECT')) return;
    cache.delete(target);
    report('click', target);
  });
  on('dblclick', (event, el) => {
    const target = window.__webwright.actionTarget(el);
    if (!toggle(target) && !textInput(target)) report('dblclick', target);
  });
  on('input', (event, el) => {
    if (!textInput(el)) return;
    const secret = window.__webwright.isSecret(el);
    report('fill', el, { secret, value: secret ? '' : (el.isContentEditable ? el.innerText : el.value) });
  });
  on('change', (event, el) => {
    if (toggle(el)) report(el.checked ? 'check' : 'uncheck', el);
    else if (el.tagName === 'SELECT') report('select', el, { values: Array.from(el.selectedOptions).map((o) => o.value) });
    else if (el.tagName === 'INPUT' && el.type === 'file') report('files', el, { values: Array.from(el.files).map((f) => f.name) });
  });
  on('keydown', (event, el) => {
    if (event.key !== 'Enter' && event.key !== 'Escape') return;
    if (event.repeat || event.isComposing) return;
    if (event.key === 'Enter' && (el.tagName === 'TEXTAREA' || el.isContentEditable)) return;
    if (el === document.body || el === document.documentElement) send({ kind: 'keyboard', value: event.key });
    else report('press', el, { value: event.key });
  });
})()
""";

    private readonly object _sync = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<Step> _steps = new();
    private readonly Dictionary<Page, string> _pages = new();
    private readonly BrowserContext _context;
    private bool _stopped;

    internal CodeRecorder(BrowserContext context) => _context = context;

    /// <summary>Raised as the recording grows, with the whole code so far.</summary>
    public event Action<string>? Changed;

    /// <summary>The C# of what has been recorded, as a program.</summary>
    public string Code
    {
        get
        {
            var code = new StringBuilder(
                """
                using TNagy.Webwright;

                await using var playwright = await Playwright.CreateAsync();
                await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = false });
                await using var context = await browser.NewContextAsync();

                """);
            lock (_sync)
            {
                var declared = new HashSet<string>();
                foreach (var step in _steps)
                {
                    // A popup's variable is declared by the action that opens it.
                    if (declared.Add(step.Page) && step.Kind != "popup")
                    {
                        code.AppendLine($"var {step.Page} = await context.NewPageAsync();");
                    }

                    if (step.Line() is { } line)
                    {
                        code.AppendLine(line);
                    }
                }
            }

            return code.ToString().ReplaceLineEndings("\n");
        }
    }

    /// <summary>Stops recording and returns the code.</summary>
    public async Task<string> StopAsync()
    {
        Task[] pending;
        lock (_sync)
        {
            _stopped = true;
            pending = _steps.Select(s => s.Frame).OfType<Task>().ToArray();
        }

        _context.EndRecording(this);
        await Task.WhenAll(pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return Code;
    }

    internal void OnNavigated(Page page, string url)
    {
        if (url is "" or "about:blank" or ":" || url.StartsWith("chrome", StringComparison.Ordinal) || url.StartsWith("data:", StringComparison.Ordinal))
        {
            return;
        }

        lock (_sync)
        {
            var name = Name(page);
            var last = _steps.LastOrDefault(s => s.Page == name);

            // A navigation right after a click or a key press is its effect, and a popup's first one the opener's.
            if (last is { Kind: "click" or "dblclick" or "press" or "keyboard" or "select" or "check" } && _clock.Elapsed - last.Time < TimeSpan.FromSeconds(3)
                || (page.Opener is not null && last is null or { Kind: "popup" }))
            {
                return;
            }

            Add(new Step { Kind = "goto", Page = name, Value = url });
        }
    }

    /// <summary>
    /// A popup has been set up. It may never navigate, or have done so before its events were being read.
    /// </summary>
    internal void OnPopup(Page popup)
    {
        lock (_sync)
        {
            if (!_stopped)
            {
                Name(popup);
            }
        }
    }

    /// <summary>A page that was already showing something when recording started.</summary>
    internal void OnExisting(Page page)
    {
        lock (_sync)
        {
            Name(page);
        }

        OnNavigated(page, page.Url);
    }

    /// <summary>Called on the protocol's receive loop, so that the order of events is kept. Must not block.</summary>
    internal void OnEvent(Page page, Frame frame, JsonElement data)
    {
        string kind;
        string? value;
        string? json;
        bool secret;
        string[] values;
        try
        {
            // The page can call the binding itself: take only what has the right shape.
            kind = data.GetProperty("kind").GetString()!;
            value = data.TryGetProperty("value", out var v) ? v.GetString() : null;
            json = data.TryGetProperty("steps", out var s) ? s.GetString() : null;
            secret = data.TryGetProperty("secret", out var p) && p.GetBoolean();
            values = data.TryGetProperty("values", out var list) ? list.EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToArray() : [];
            if (kind is not ("click" or "dblclick" or "fill" or "check" or "uncheck" or "select" or "files" or "press" or "keyboard"))
            {
                return;
            }

            var steps = json is null ? null : LocatorGenerator.Parse(json);
            if ((steps is null) != (kind == "keyboard"))
            {
                return;
            }

            var step = new Step { Kind = kind, Value = value, Secret = secret, Values = values, Steps = steps };
            if (steps is not null)
            {
                // Rejects steps that cannot be written.
                CSharpCode.Locator("page", steps);
            }

            if (!frame.IsMainFrame)
            {
                step.Frame = LocatorGenerator.FrameStepsAsync(frame, CancellationToken.None);
                _ = step.Frame.ContinueWith(t => { _ = t.Exception; RaiseChanged(); }, TaskScheduler.Default);
            }

            lock (_sync)
            {
                step.Page = Name(page);
                Add(step);
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or NullReferenceException or WebwrightException)
        {
            // Not an event of the recorder's script.
        }
    }

    // Callers hold _sync.
    private string Name(Page page)
    {
        if (!_pages.TryGetValue(page, out var name))
        {
            _pages[page] = name = _pages.Count == 0 ? "page" : "page" + _pages.Count;

            // The action that opened a popup is the one that has to be waited around.
            if (page.Opener is { } opener && _pages.TryGetValue(opener, out var openerName)
                && _steps.LastOrDefault(s => s.Page == openerName) is { Kind: "click" or "press" } opening)
            {
                opening.Popup = name;
                _steps.Add(new Step { Kind = "popup", Page = name, Time = _clock.Elapsed });
            }
        }

        return name;
    }

    // Callers hold _sync.
    private void Add(Step step)
    {
        if (_stopped)
        {
            return;
        }

        step.Time = _clock.Elapsed;
        var last = _steps.Count > 0 ? _steps[^1] : null;
        if (last is not null && last.Page == step.Page && last.SameTarget(step))
        {
            // Typing is one fill; the second click of a double click turns the first into it.
            if (step.Kind == "fill" && last.Kind == "fill" || step.Kind == "dblclick" && last.Kind == "click")
            {
                _steps[^1] = step;
                RaiseChanged();
                return;
            }
        }

        _steps.Add(step);
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        if (Changed is { } changed)
        {
            _context.Events.Post(() => changed(Code));
        }
    }

    private sealed class Step
    {
        public string Kind { get; init; } = string.Empty;

        public string Page { get; set; } = string.Empty;

        public string? Value { get; init; }

        public bool Secret { get; init; }

        public string[] Values { get; init; } = [];

        public IReadOnlyList<LocatorStep>? Steps { get; init; }

        public Task<IReadOnlyList<LocatorStep>>? Frame { get; set; }

        /// <summary>The variable for the popup this action opens.</summary>
        public string? Popup { get; set; }

        public TimeSpan Time { get; set; }

        public bool SameTarget(Step other) =>
            Steps is not null && other.Steps is not null && LocatorStep.Serialize(Steps) == LocatorStep.Serialize(other.Steps);

        public string? Line()
        {
            if (Kind == "popup")
            {
                return null;
            }

            if (Kind == "goto")
            {
                return $"await {Page}.GotoAsync({CSharpCode.Literal(Value!)});";
            }

            if (Kind == "keyboard")
            {
                return $"await {Page}.Keyboard.PressAsync({CSharpCode.Literal(Value ?? string.Empty)});";
            }

            IReadOnlyList<LocatorStep> steps = Steps!;
            if (Frame is not null)
            {
                if (!Frame.IsCompletedSuccessfully)
                {
                    return $"// {CSharpCode.Comment(Kind)}: the frame it happened in could not be located.";
                }

                steps = [.. Frame.Result, .. steps];
            }

            var target = CSharpCode.Locator(Page, steps);
            var call = Kind switch
            {
                "click" => "ClickAsync()",
                "dblclick" => "DblClickAsync()",
                "fill" => Secret
                    ? "FillAsync(Environment.GetEnvironmentVariable(\"WEBWRIGHT_PASSWORD\") ?? \"\")"
                    : $"FillAsync({CSharpCode.Literal(Value ?? string.Empty)})",
                "check" => "CheckAsync()",
                "uncheck" => "UncheckAsync()",
                "press" => $"PressAsync({CSharpCode.Literal(Value ?? string.Empty)})",
                "select" => $"SelectOptionAsync(new[] {{ {string.Join(", ", Values.Select(CSharpCode.Literal))} }})",
                _ => null,
            };
            if (call is null)
            {
                return $"// await {target}.SetInputFilesAsync(...); // chosen: {string.Join(", ", Values.Select(CSharpCode.Comment))}";
            }

            return Popup is null
                ? $"await {target}.{call};"
                : $"var {Popup} = await {Page}.RunAndWaitForPopupAsync(() => {target}.{call});";
        }
    }
}
