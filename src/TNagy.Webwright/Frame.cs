using System.Text.Json;
using System.Text.RegularExpressions;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>A document of a page: the main frame or an iframe, same-origin or cross-origin.</summary>
public sealed partial class Frame : ILocatorScope, IFrame
{
    private string _url = string.Empty;

    internal Frame(Page page, string id, CdpSession session)
    {
        Page = page;
        Id = id;
        Session = session;
        Webmcp = new WebMCP(this);
    }

    /// <summary>The WebMCP tools this frame registers. See <see cref="IWebMCP"/>.</summary>
    public IWebMCP Webmcp { get; }

    /// <summary>The page the frame is in.</summary>
    public Page Page { get; }

    /// <summary>The frame's name attribute; empty when it has none.</summary>
    public string Name { get; internal set; } = string.Empty;

    /// <summary>The URL as last reported by the browser.</summary>
    public string Url
    {
        get => IsMainFrame ? Page.Url : _url;
        internal set => _url = value;
    }

    /// <summary>Null for the main frame.</summary>
    public Frame? ParentFrame { get; internal set; }

    /// <summary>The frames directly inside this one.</summary>
    public IReadOnlyList<Frame> ChildFrames => Page.ChildFramesOf(this);

    /// <summary>True once the frame has been removed from the page.</summary>
    public bool IsDetached { get; internal set; }

    /// <summary>Whether this is the page's top frame.</summary>
    public bool IsMainFrame => ReferenceEquals(this, Page.MainFrame);

    internal string Id { get; }

    /// <summary>The protocol session that renders this frame; cross-site frames have their own.</summary>
    internal CdpSession Session { get; set; }

    internal string? LoaderId { get; set; }

    /// <summary>The main-world execution context of the frame in each session that reported one.</summary>
    internal Dictionary<CdpSession, int> Contexts { get; } = new();

    // ----- Locators -----

    /// <summary>Creates a locator for elements in this frame.</summary>
    public Locator Locator(string selector) => Root().Locate(selector);

    // The page methods that take a selector act on one element. A strict context fails when several match; otherwise the first is used.
    internal Locator Target(string selector) => Page.Context.StrictSelectors ? Locator(selector) : Locator(selector).First;

    /// <summary>Enters an iframe of this frame.</summary>
    public FrameLocator FrameLocator(string selector) => Locator(selector).ContentFrame;

    /// <inheritdoc/>
    public Locator GetByText(string text, bool exact = false) => Root().GetByText(text, exact);

    /// <inheritdoc/>
    public Locator GetByText(Regex text) => Root().GetByText(text);

    /// <inheritdoc/>
    public Locator GetByRole(string role, GetByRoleOptions? options = null) => Root().GetByRole(role, options);

    /// <inheritdoc/>
    public Locator GetByLabel(string text, bool exact = false) => Root().GetByLabel(text, exact);

    /// <inheritdoc/>
    public Locator GetByLabel(Regex text) => Root().GetByLabel(text);

    /// <inheritdoc/>
    public Locator GetByPlaceholder(string text, bool exact = false) => Root().GetByPlaceholder(text, exact);

    /// <inheritdoc/>
    public Locator GetByPlaceholder(Regex text) => Root().GetByPlaceholder(text);

    /// <inheritdoc/>
    public Locator GetByAltText(string text, bool exact = false) => Root().GetByAltText(text, exact);

    /// <inheritdoc/>
    public Locator GetByAltText(Regex text) => Root().GetByAltText(text);

    /// <inheritdoc/>
    public Locator GetByTestId(string testId) => Root().GetByTestId(testId);

    /// <inheritdoc/>
    public Locator GetByTestId(Regex testId) => Root().GetByTestId(testId);

    /// <inheritdoc/>
    public Locator GetByTitle(string text, bool exact = false) => Root().GetByTitle(text, exact);

    /// <inheritdoc/>
    public Locator GetByTitle(Regex text) => Root().GetByTitle(text);

    private Locator Root() => new(Page, Array.Empty<LocatorStep>(), IsMainFrame ? null : this);

    // ----- Content and evaluation -----

    /// <summary>
    /// Evaluates a JavaScript expression in this frame and returns its JSON-serializable result. When the expression
    /// is a function, it is called and its result returned.
    /// </summary>
    public async Task<T?> EvaluateAsync<T>(string expression, CancellationToken cancellationToken = default)
    {
        await WaitForContextAsync(cancellationToken).ConfigureAwait(false);
        var remote = await EvaluateRemoteAsync(Script.AsExpression(expression), returnByValue: true, cancellationToken).ConfigureAwait(false);
        return Script.IsFunction(remote)
            ? await EvaluateAsync<T>(expression, null, cancellationToken).ConfigureAwait(false)
            : Json.ValueOf<T>(remote);
    }

    /// <inheritdoc cref="Page.EvaluateAsync{T}(string, object?, CancellationToken)"/>
    public async Task<T?> EvaluateAsync<T>(string expression, object? arg, CancellationToken cancellationToken = default) =>
        Json.ValueOf<T>(await EvaluateWithArgumentAsync(expression, arg, returnByValue: true, cancellationToken).ConfigureAwait(false));

    /// <inheritdoc cref="Page.EvaluateHandleAsync"/>
    public async Task<JSHandle> EvaluateHandleAsync(string expression, object? arg = null, CancellationToken cancellationToken = default)
    {
        var remote = await EvaluateWithArgumentAsync(expression, arg, returnByValue: false, cancellationToken).ConfigureAwait(false);
        return JSHandle.Wrap(Session, this, remote);
    }

    private async Task<JsonElement> EvaluateWithArgumentAsync(string expression, object? arg, bool returnByValue, CancellationToken cancellationToken)
    {
        await WaitForContextAsync(cancellationToken).ConfigureAwait(false);
        var evaluated = await EvaluateRemoteAsync(Script.AsExpression(expression), returnByValue: false, cancellationToken).ConfigureAwait(false);
        return await Script.CompleteAsync(Session, evaluated, arg, returnByValue, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Waits until a JavaScript expression evaluates to a truthy value in this frame.</summary>
    public Task WaitForFunctionAsync(string expression, double? timeout = null, CancellationToken cancellationToken = default) =>
        Waiter.PollAsync(
            async ct =>
            {
                try
                {
                    var remote = await EvaluateRemoteAsync(Script.AsPredicate(expression), returnByValue: true, ct).ConfigureAwait(false);
                    return Json.ValueOf<bool>(remote) ? Attempt<bool>.Done(true) : Attempt<bool>.Pending("expression is falsy");
                }
                catch (CdpException ex) when (!IsDetached)
                {
                    return Attempt<bool>.Pending(ex.Message);
                }
            },
            timeout ?? Page.DefaultTimeout,
            $"waiting for function \"{expression}\"",
            cancellationToken);

    /// <summary>Waits until the frame's document has loaded.</summary>
    public Task WaitForLoadStateAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        WaitForFunctionAsync("document.readyState === 'complete'", timeout, cancellationToken);

    /// <summary>Waits until the frame's URL equals <paramref name="url"/> exactly.</summary>
    public Task WaitForUrlAsync(string url, double? timeout = null, CancellationToken cancellationToken = default)
    {
        var expected = Page.Context.ResolveUrl(url);
        return WaitForUrlAsync(candidate => candidate == expected, $"waiting for URL \"{url}\"", timeout, cancellationToken);
    }

    /// <summary>Waits until the frame's URL matches <paramref name="url"/>.</summary>
    public Task WaitForUrlAsync(Regex url, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        return WaitForUrlAsync(url.IsMatch, $"waiting for URL matching {url}", timeout, cancellationToken);
    }

    /// <summary>Waits until a predicate returns true for the frame's URL.</summary>
    public Task WaitForUrlAsync(Func<string, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default) =>
        WaitForUrlAsync(predicate, "waiting for URL predicate", timeout, cancellationToken);

    private Task WaitForUrlAsync(Func<string, bool> predicate, string description, double? timeout, CancellationToken cancellationToken) =>
        Waiter.PollAsync(
            _ => Task.FromResult(predicate(Url) ? Attempt<bool>.Done(true) : Attempt<bool>.Pending($"URL is \"{Url}\"")),
            timeout ?? Page.DefaultTimeout,
            description,
            cancellationToken);

    /// <summary>The title of the document.</summary>
    public async Task<string> TitleAsync(CancellationToken cancellationToken = default) =>
        await EvaluateAsync<string>("document.title", cancellationToken).ConfigureAwait(false) ?? string.Empty;

    /// <summary>The full serialized HTML of the frame's document.</summary>
    public async Task<string> ContentAsync(CancellationToken cancellationToken = default) =>
        await EvaluateAsync<string>(
            "(document.doctype ? '<!DOCTYPE html>' : '') + document.documentElement.outerHTML",
            cancellationToken).ConfigureAwait(false) ?? string.Empty;

    // ----- Script and style tags -----

    /// <summary>Adds a script element to the document and waits for it to load.</summary>
    public async Task<ElementHandle> AddScriptTagAsync(ScriptTagOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var content = await TagContentAsync(options.Url, options.Path, options.Content, cancellationToken).ConfigureAwait(false);
        if (options.Path is { } path)
        {
            content += "\n//# sourceURL=" + path.Replace("\n", string.Empty);
        }

        return await AddTagAsync(
            """
(args) => new Promise((resolve, reject) => {
  const script = document.createElement('script');
  if (args.type) script.type = args.type;
  if (args.url) script.src = args.url; else script.text = args.content;
  const waits = args.url || args.type === 'module';
  script.onload = () => resolve(script);
  script.onerror = () => reject(new Error('The script could not be loaded: ' + (args.url || 'inline')));
  (document.head || document.documentElement).appendChild(script);
  if (!waits) resolve(script);
  // Inline modules report no load event; run a later module to know this one has run.
  if (!args.url && args.type === 'module') setTimeout(() => resolve(script), 0);
})
""",
            new { url = options.Url, content, type = options.Type },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds a stylesheet link or style element to the document and waits for it to load.</summary>
    public async Task<ElementHandle> AddStyleTagAsync(StyleTagOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var content = await TagContentAsync(options.Url, options.Path, options.Content, cancellationToken).ConfigureAwait(false);
        return await AddTagAsync(
            """
(args) => new Promise((resolve, reject) => {
  const element = document.createElement(args.url ? 'link' : 'style');
  if (args.url) { element.rel = 'stylesheet'; element.href = args.url; } else element.textContent = args.content;
  element.onload = () => resolve(element);
  element.onerror = () => reject(new Error('The stylesheet could not be loaded: ' + (args.url || 'inline')));
  (document.head || document.documentElement).appendChild(element);
  if (!args.url) resolve(element);
})
""",
            new { url = options.Url, content },
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string?> TagContentAsync(string? url, string? path, string? content, CancellationToken cancellationToken)
    {
        if ((url is null ? 0 : 1) + (path is null ? 0 : 1) + (content is null ? 0 : 1) != 1)
        {
            throw new ArgumentException("Set exactly one of Url, Path and Content.");
        }

        return path is null ? content : await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ElementHandle> AddTagAsync(string function, object argument, CancellationToken cancellationToken) =>
        (await EvaluateHandleAsync(function, argument, cancellationToken).ConfigureAwait(false)).AsElement()!;

    /// <summary>A short description, for messages.</summary>
    public override string ToString() => IsMainFrame ? "main frame" : $"frame(\"{(Name.Length > 0 ? Name : Url)}\")";

    // ----- Protocol access -----

    private Task WaitForContextAsync(CancellationToken cancellationToken) =>
        IsMainFrame
            ? Task.CompletedTask
            : Waiter.PollAsync(
                _ => Task.FromResult(Page.ContextIdOf(this) is not null || IsDetached
                    ? Attempt<bool>.Done(true)
                    : Attempt<bool>.Pending("the frame has no execution context yet")),
                Page.DefaultTimeout,
                $"waiting for {this}",
                cancellationToken);

    internal async Task<JsonElement> EvaluateRemoteAsync(string expression, bool returnByValue, CancellationToken cancellationToken)
    {
        if (IsMainFrame)
        {
            return await Page.EvaluateRemoteAsync(expression, returnByValue, cancellationToken).ConfigureAwait(false);
        }

        if (IsDetached)
        {
            throw new CdpException("Runtime.evaluate", "the frame has been detached");
        }

        var contextId = Page.ContextIdOf(this)
            ?? throw new CdpException("Runtime.evaluate", "the frame has no execution context yet");
        var response = await Session.SendAsync(
            "Runtime.evaluate",
            new { expression, returnByValue, awaitPromise = true, contextId },
            cancellationToken).ConfigureAwait(false);
        if (response.TryGetProperty("exceptionDetails", out var details))
        {
            throw new EvaluationException(Page.DescribeException(details));
        }

        return response.GetProperty("result").Clone();
    }

    /// <summary>
    /// Evaluates a call on the injected engine, injecting it first into documents that missed it
    /// (some initial empty documents). The call must not return null or undefined.
    /// </summary>
    internal async Task<JsonElement> CallEngineAsync(string call, bool returnByValue, CancellationToken cancellationToken)
    {
        var expression = $"window.__webwright ? window.__webwright.{call} : null";
        var result = await EvaluateRemoteAsync(expression, returnByValue, cancellationToken).ConfigureAwait(false);
        if (result.TryGetProperty("subtype", out var subtype) && subtype.GetString() == "null")
        {
            await EnsureEngineAsync(cancellationToken).ConfigureAwait(false);
            result = await EvaluateRemoteAsync(expression, returnByValue, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    internal Task EnsureEngineAsync(CancellationToken cancellationToken) =>
        EvaluateRemoteAsync(PageScript.Source + "\n;void 0", returnByValue: true, cancellationToken);

    /// <summary>Calls a function with <c>this</c> bound to a remote object of this frame.</summary>
    internal Task<JsonElement> CallFunctionAsync(string objectId, string functionDeclaration, IReadOnlyList<object?> arguments, bool returnByValue, CancellationToken cancellationToken) =>
        Page.CallFunctionAsync(Session, objectId, functionDeclaration, arguments, returnByValue, cancellationToken);

    /// <summary>The object id, in the parent frame, of the iframe element that holds this frame.</summary>
    internal async Task<string> OwnerElementAsync(CancellationToken cancellationToken)
    {
        var parent = ParentFrame ?? throw new CdpException("DOM.getFrameOwner", "the frame has been detached");
        var session = parent.Session;
        await session.SendAsync("DOM.enable", null, cancellationToken).ConfigureAwait(false);
        var owner = await session.SendAsync("DOM.getFrameOwner", new { frameId = Id }, cancellationToken).ConfigureAwait(false);
        var resolved = await session.SendAsync(
            "DOM.resolveNode", new { backendNodeId = owner.GetProperty("backendNodeId").GetInt32() }, cancellationToken).ConfigureAwait(false);
        await parent.EnsureEngineAsync(cancellationToken).ConfigureAwait(false);
        return resolved.GetProperty("object").GetProperty("objectId").GetString()!;
    }

    /// <summary>Converts a rectangle in this frame's viewport to the page's viewport.</summary>
    internal async Task<BoundingBox> ToPageBoxAsync(BoundingBox box, CancellationToken cancellationToken)
    {
        for (var frame = this; !frame.IsMainFrame; frame = frame.ParentFrame!)
        {
            var owner = await frame.OwnerElementAsync(cancellationToken).ConfigureAwait(false);
            var result = await frame.ParentFrame!.CallFunctionAsync(
                owner,
                "function(x, y, w, h){ return window.__webwright.frameBox(this, x, y, w, h); }",
                new object?[] { box.X, box.Y, box.Width, box.Height },
                returnByValue: true,
                cancellationToken).ConfigureAwait(false);
            _ = Script.ReleaseAsync(frame.ParentFrame!.Session, owner);
            var value = result.GetProperty("value");
            box = new BoundingBox(
                value.GetProperty("x").GetDouble(),
                value.GetProperty("y").GetDouble(),
                value.GetProperty("width").GetDouble(),
                value.GetProperty("height").GetDouble());
        }

        return box;
    }
}
