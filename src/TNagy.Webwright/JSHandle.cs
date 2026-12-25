using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>
/// A reference to a JavaScript value in a frame or worker. It keeps the object alive until disposed, and becomes
/// unusable when its document goes away.
/// </summary>
public class JSHandle : IAsyncDisposable
{
    private readonly Frame? _frame;

    internal JSHandle(CdpSession session, Frame? frame, JsonElement remote)
    {
        Session = session;
        _frame = frame;
        Remote = remote;
        ObjectId = remote.TryGetProperty("objectId", out var id) ? id.GetString() : null;
    }

    internal CdpSession Session { get; }

    /// <summary>Null for primitive values.</summary>
    internal string? ObjectId { get; }

    internal JsonElement Remote { get; }

    internal static JSHandle Wrap(CdpSession session, Frame? frame, JsonElement remote) =>
        frame is not null && remote.TryGetProperty("subtype", out var subtype) && subtype.GetString() == "node"
            ? new ElementHandle(frame, remote)
            : new JSHandle(session, frame, remote);

    /// <summary>This handle as an element, or null when it does not refer to a DOM node.</summary>
    public ElementHandle? AsElement() => this as ElementHandle;

    /// <summary>A copy of the value. DOM nodes and functions come back as empty objects.</summary>
    public async Task<T?> JsonValueAsync<T>(CancellationToken cancellationToken = default) =>
        ObjectId is null
            ? Json.ValueOf<T>(Remote)
            : Json.ValueOf<T>(await Script.CallAsync(Session, ObjectId, "function() { return this; }", [], returnByValue: true, cancellationToken).ConfigureAwait(false));

    /// <summary>Runs a function with the value and <paramref name="arg"/>, e.g. <c>"(list, n) =&gt; list[n]"</c>.</summary>
    public async Task<T?> EvaluateAsync<T>(string function, object? arg = null, CancellationToken cancellationToken = default) =>
        Json.ValueOf<T>(await CallAsync(function, [this, arg], returnByValue: true, cancellationToken).ConfigureAwait(false));

    /// <summary>Like <see cref="EvaluateAsync{T}"/>, returning a reference to the result.</summary>
    public async Task<JSHandle> EvaluateHandleAsync(string function, object? arg = null, CancellationToken cancellationToken = default) =>
        Wrap(Session, _frame, await CallAsync(function, [this, arg], returnByValue: false, cancellationToken).ConfigureAwait(false));

    /// <summary>A reference to a property of the object; its value is undefined when there is none.</summary>
    public async Task<JSHandle> GetPropertyAsync(string name, CancellationToken cancellationToken = default) =>
        Wrap(Session, _frame, await CallAsync("function(name) { return this[name]; }", [name], returnByValue: false, cancellationToken).ConfigureAwait(false));

    /// <summary>The object's own enumerable properties.</summary>
    public async Task<IReadOnlyDictionary<string, JSHandle>> GetPropertiesAsync(CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, JSHandle>();
        if (ObjectId is null)
        {
            return result;
        }

        var response = await Session.SendAsync("Runtime.getProperties", new { objectId = ObjectId, ownProperties = true }, cancellationToken).ConfigureAwait(false);
        foreach (var property in response.GetProperty("result").EnumerateArray())
        {
            if (property.GetProperty("enumerable").GetBoolean() && property.TryGetProperty("value", out var value))
            {
                result[property.GetProperty("name").GetString()!] = Wrap(Session, _frame, value.Clone());
            }
        }

        return result;
    }

    /// <summary>Releases the reference.</summary>
    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (ObjectId is not null)
        {
            await Script.ReleaseAsync(Session, ObjectId).ConfigureAwait(false);
        }
    }

    public override string ToString() =>
        Remote.TryGetProperty("description", out var description) ? "JSHandle: " + description.GetString()
        : Remote.TryGetProperty("value", out var value) ? "JSHandle: " + value
        : "JSHandle: undefined";

    // A primitive has no object to call the function on; the global object stands in.
    private async Task<JsonElement> CallAsync(string function, IReadOnlyList<object?> arguments, bool returnByValue, CancellationToken cancellationToken)
    {
        var target = ObjectId;
        if (target is null)
        {
            var global = _frame is not null
                ? await _frame.EvaluateRemoteAsync("globalThis", returnByValue: false, cancellationToken).ConfigureAwait(false)
                : (await Session.SendAsync("Runtime.evaluate", new { expression = "globalThis" }, cancellationToken).ConfigureAwait(false)).GetProperty("result");
            target = global.GetProperty("objectId").GetString()!;
        }

        return await Script.CallAsync(Session, target, function, arguments, returnByValue, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// A reference to one DOM node. Unlike a <see cref="Locator"/> it is not looked up again, so it stops working when
/// the page replaces the element. Prefer locators where possible.
/// </summary>
public sealed class ElementHandle : JSHandle
{
    internal ElementHandle(Frame scope, JsonElement remote)
        : base(scope.Session, scope, remote) => Scope = scope;

    internal ElementHandle(Frame scope, string objectId)
        : this(scope, JsonSerializer.SerializeToElement(new { type = "object", subtype = "node", objectId }))
    {
    }

    /// <summary>The frame that contains the element.</summary>
    internal Frame Scope { get; }

    /// <summary>A node is always an object.</summary>
    internal new string ObjectId => base.ObjectId!;

    private Locator Pinned => new(this);

    // ----- Actions and state -----

    public Task ClickAsync(ClickOptions? options = null, CancellationToken cancellationToken = default) => Pinned.ClickAsync(options, cancellationToken);

    public Task HoverAsync(ActionOptions? options = null, CancellationToken cancellationToken = default) => Pinned.HoverAsync(options, cancellationToken);

    public Task FillAsync(string value, ActionOptions? options = null, CancellationToken cancellationToken = default) => Pinned.FillAsync(value, options, cancellationToken);

    public Task PressAsync(string key, ActionOptions? options = null, CancellationToken cancellationToken = default) => Pinned.PressAsync(key, options, cancellationToken);

    public Task CheckAsync(ActionOptions? options = null, CancellationToken cancellationToken = default) => Pinned.CheckAsync(options, cancellationToken);

    public Task UncheckAsync(ActionOptions? options = null, CancellationToken cancellationToken = default) => Pinned.UncheckAsync(options, cancellationToken);

    public Task ScrollIntoViewIfNeededAsync(double? timeout = null, CancellationToken cancellationToken = default) => Pinned.ScrollIntoViewIfNeededAsync(timeout, cancellationToken);

    public Task<string?> TextContentAsync(CancellationToken cancellationToken = default) => Pinned.TextContentAsync(null, cancellationToken);

    public Task<string?> InnerTextAsync(CancellationToken cancellationToken = default) => Pinned.InnerTextAsync(null, cancellationToken);

    public Task<string?> InnerHTMLAsync(CancellationToken cancellationToken = default) => Pinned.InnerHTMLAsync(null, cancellationToken);

    public Task<string?> InputValueAsync(CancellationToken cancellationToken = default) => Pinned.InputValueAsync(null, cancellationToken);

    public Task<string?> GetAttributeAsync(string name, CancellationToken cancellationToken = default) => Pinned.GetAttributeAsync(name, null, cancellationToken);

    public Task<BoundingBox?> BoundingBoxAsync(CancellationToken cancellationToken = default) => Pinned.BoundingBoxAsync(null, cancellationToken);

    public Task<bool> IsVisibleAsync(CancellationToken cancellationToken = default) => Pinned.IsVisibleAsync(cancellationToken);

    public Task<byte[]> ScreenshotAsync(ScreenshotOptions? options = null, CancellationToken cancellationToken = default) => Pinned.ScreenshotAsync(options, cancellationToken);

    /// <inheritdoc cref="Locator.SetInputFilesAsync(string, double?, CancellationToken)"/>
    public Task SetInputFilesAsync(string path, double? timeout = null, CancellationToken cancellationToken = default) => Pinned.SetInputFilesAsync(path, timeout, cancellationToken);

    /// <inheritdoc cref="Locator.SetInputFilesAsync(string, double?, CancellationToken)"/>
    public Task SetInputFilesAsync(IEnumerable<string> paths, double? timeout = null, CancellationToken cancellationToken = default) => Pinned.SetInputFilesAsync(paths, timeout, cancellationToken);

    /// <inheritdoc cref="Locator.SetInputFilesAsync(FilePayload, double?, CancellationToken)"/>
    public Task SetInputFilesAsync(FilePayload file, double? timeout = null, CancellationToken cancellationToken = default) => Pinned.SetInputFilesAsync(file, timeout, cancellationToken);

    /// <inheritdoc cref="Locator.SetInputFilesAsync(FilePayload, double?, CancellationToken)"/>
    public Task SetInputFilesAsync(IEnumerable<FilePayload> files, double? timeout = null, CancellationToken cancellationToken = default) => Pinned.SetInputFilesAsync(files, timeout, cancellationToken);

    /// <summary>The frame shown by this iframe element, or null for other elements.</summary>
    public async Task<Frame?> ContentFrameAsync(CancellationToken cancellationToken = default)
    {
        var name = await CallValueAsync<string>("function() { return this.nodeName; }", cancellationToken).ConfigureAwait(false);
        return name is "IFRAME" or "FRAME" or "OBJECT"
            ? await Scope.Page.ContentFrameAsync(Scope, ObjectId, cancellationToken).ConfigureAwait(false)
            : null;
    }

    // ----- Used by locators -----

    internal Task<JsonElement> CallAsync(string functionDeclaration, CancellationToken cancellationToken, params object?[] arguments) =>
        Scope.CallFunctionAsync(ObjectId, functionDeclaration, arguments, returnByValue: true, cancellationToken);

    internal async Task<T?> CallValueAsync<T>(string functionDeclaration, CancellationToken cancellationToken, params object?[] arguments)
    {
        var result = await CallAsync(functionDeclaration, cancellationToken, arguments).ConfigureAwait(false);
        return Json.ValueOf<T>(result);
    }

    internal async Task<ElementState> InspectAsync(CancellationToken cancellationToken)
    {
        var result = await CallAsync("function(){ return window.__webwright.inspect(this); }", cancellationToken).ConfigureAwait(false);
        return ElementState.Parse(result.GetProperty("value"));
    }

    /// <summary>The element's rectangle in the page's viewport.</summary>
    internal async Task<BoundingBox> ViewportBoxAsync(CancellationToken cancellationToken)
    {
        var rect = (await CallAsync(
            "function(){ const r = this.getBoundingClientRect(); return { x: r.left, y: r.top, width: r.width, height: r.height }; }",
            cancellationToken).ConfigureAwait(false)).GetProperty("value");
        return await Scope.ToPageBoxAsync(
            new BoundingBox(rect.GetProperty("x").GetDouble(), rect.GetProperty("y").GetDouble(), rect.GetProperty("width").GetDouble(), rect.GetProperty("height").GetDouble()),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Scrolls the element into view and returns the point, in the page's viewport, to send input to.</summary>
    internal async Task<ActionPoint> PointAsync(Position? position, bool checkStable, CancellationToken cancellationToken)
    {
        var result = await CallAsync("function(p, s){ return window.__webwright.point(this, p, s); }", cancellationToken, position, checkStable).ConfigureAwait(false);
        var point = Parse(result.GetProperty("value"));

        // In a frame, translate through each iframe element up to the main frame, scrolling and hit testing on the way.
        for (var frame = Scope; !frame.IsMainFrame; frame = frame.ParentFrame!)
        {
            var owner = await frame.OwnerElementAsync(cancellationToken).ConfigureAwait(false);
            var mapped = await frame.ParentFrame!.CallFunctionAsync(
                owner,
                "function(x, y, s){ return window.__webwright.framePoint(this, x, y, s); }",
                new object?[] { point.X, point.Y, checkStable },
                returnByValue: true,
                cancellationToken).ConfigureAwait(false);
            _ = Script.ReleaseAsync(frame.ParentFrame!.Session, owner);
            var outer = Parse(mapped.GetProperty("value"));
            point = outer with { Hit = point.Hit && outer.Hit, Stable = point.Stable && outer.Stable };
        }

        return point;

        static ActionPoint Parse(JsonElement value) => new(
            value.GetProperty("x").GetDouble(),
            value.GetProperty("y").GetDouble(),
            value.GetProperty("hit").GetBoolean(),
            value.GetProperty("stable").GetBoolean());
    }
}
