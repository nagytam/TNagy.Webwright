using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>The kind of DOM change to break on.</summary>
public enum DomBreakpointType
{
    /// <summary>A node is added or removed anywhere below the element.</summary>
    SubtreeModified,

    /// <summary>An attribute of the element changes.</summary>
    AttributeModified,

    /// <summary>The element is removed.</summary>
    NodeRemoved,
}

/// <summary>A JavaScript stack frame. Lines and columns are one-based.</summary>
public sealed record DomBreakpointFrame(string FunctionName, string Url, int LineNumber, int ColumnNumber);

/// <summary>A DOM change made by script, with the stack that made it (innermost frame first).</summary>
public sealed record DomBreakpointHit(DomBreakpointType Type, IReadOnlyList<DomBreakpointFrame> Stack);

/// <summary>
/// DOM change breakpoints, to find out which script changes an element. The page is paused at the change just long
/// enough to read the stack and is then resumed, so tests do not block. Changes made by the HTML parser do not hit.
/// </summary>
public sealed class DomBreakpoints
{
    private readonly Page _page;
    private readonly object _sync = new();
    private readonly List<DomBreakpointHit> _hits = new();
    private readonly Dictionary<string, string> _scriptUrls = new();
    private readonly List<(DomBreakpointType Type, string ObjectId)> _set = new();
    private bool _enabled;

    internal DomBreakpoints(Page page)
    {
        _page = page;
        page.Session.EventReceived += OnEvent;
    }

    /// <summary>Raised for every hit.</summary>
    public event Action<DomBreakpointHit>? Hit;

    /// <summary>The hits recorded so far.</summary>
    public IReadOnlyList<DomBreakpointHit> Hits
    {
        get
        {
            lock (_sync)
            {
                return _hits.ToArray();
            }
        }
    }

    /// <summary>Breaks when script makes this kind of change to the element.</summary>
    public async Task SetAsync(Locator locator, DomBreakpointType type, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(locator);
        if (!_enabled)
        {
            _enabled = true;
            await _page.Session.SendAsync("Debugger.enable", null, cancellationToken).ConfigureAwait(false);
        }

        var objectId = await SingleElement.ObjectIdAsync(locator, cancellationToken).ConfigureAwait(false);
        var nodeId = await SingleElement.NodeIdAsync(_page, objectId, cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("DOMDebugger.setDOMBreakpoint", new { nodeId, type = Name(type) }, cancellationToken).ConfigureAwait(false);
        _set.Add((type, objectId));
    }

    /// <summary>Removes every breakpoint and detaches the debugger.</summary>
    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        foreach (var (type, objectId) in _set)
        {
            try
            {
                var nodeId = await SingleElement.NodeIdAsync(_page, objectId, cancellationToken).ConfigureAwait(false);
                await _page.Session.SendAsync("DOMDebugger.removeDOMBreakpoint", new { nodeId, type = Name(type) }, cancellationToken).ConfigureAwait(false);
            }
            catch (CdpException)
            {
                // The element's document is gone, and its breakpoints with it.
            }
        }

        foreach (var objectId in _set.Select(s => s.ObjectId).Distinct())
        {
            await Script.ReleaseAsync(_page.Session, objectId).ConfigureAwait(false);
        }

        _set.Clear();
        if (_enabled)
        {
            await _page.Session.SendAsync("Debugger.disable", null, cancellationToken).ConfigureAwait(false);
            _enabled = false;
        }
    }

    /// <summary>Waits until at least one hit has been recorded and returns the first.</summary>
    public Task<DomBreakpointHit> WaitForHitAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        Waiter.PollAsync(
            _ => Task.FromResult(Hits is [var first, ..]
                ? Attempt<DomBreakpointHit>.Done(first)
                : Attempt<DomBreakpointHit>.Pending("no DOM change was made by script")),
            timeout ?? _page.DefaultTimeout,
            "waiting for a DOM breakpoint",
            cancellationToken);

    private static string Name(DomBreakpointType type) => type switch
    {
        DomBreakpointType.SubtreeModified => "subtree-modified",
        DomBreakpointType.AttributeModified => "attribute-modified",
        DomBreakpointType.NodeRemoved => "node-removed",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    private void OnEvent(string method, JsonElement parameters)
    {
        if (method == "Debugger.scriptParsed")
        {
            lock (_sync)
            {
                _scriptUrls[parameters.GetProperty("scriptId").GetString()!] = parameters.GetProperty("url").GetString() ?? string.Empty;
            }
        }
        else if (method == "Debugger.paused" && _enabled)
        {
            DomBreakpointHit? hit = null;
            if (parameters.GetProperty("reason").GetString() == "DOM")
            {
                var type = parameters.GetProperty("data").GetProperty("type").GetString();
                var frames = parameters.GetProperty("callFrames").EnumerateArray().Select(Frame).ToArray();
                hit = new DomBreakpointHit(Enum.GetValues<DomBreakpointType>().First(t => Name(t) == type), frames);
                lock (_sync)
                {
                    _hits.Add(hit);
                }
            }

            // Resume every pause (including "debugger" statements), or the page would hang.
            _ = ResumeAsync(hit);
        }
    }

    private async Task ResumeAsync(DomBreakpointHit? hit)
    {
        try
        {
            await _page.Session.SendAsync("Debugger.resume").ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The page closed or already resumed.
        }

        if (hit is not null && Hit is { } handler)
        {
            _ = Task.Run(() => handler(hit));
        }
    }

    private DomBreakpointFrame Frame(JsonElement frame)
    {
        var location = frame.GetProperty("location");
        string? url;
        lock (_sync)
        {
            url = _scriptUrls.GetValueOrDefault(location.GetProperty("scriptId").GetString()!);
        }

        var name = frame.GetProperty("functionName").GetString();
        return new DomBreakpointFrame(
            string.IsNullOrEmpty(name) ? "(anonymous)" : name,
            url ?? string.Empty,
            location.GetProperty("lineNumber").GetInt32() + 1,
            location.TryGetProperty("columnNumber", out var column) ? column.GetInt32() + 1 : 1);
    }
}
