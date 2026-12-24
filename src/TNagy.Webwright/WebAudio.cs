using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>A Web Audio context of the page.</summary>
/// <param name="ContextId">Identifies it in other calls.</param>
/// <param name="ContextType">"realtime" or "offline".</param>
/// <param name="State">"suspended", "running" or "closed".</param>
/// <param name="SampleRate">In hertz.</param>
public sealed record AudioContextInfo(string ContextId, string ContextType, string State, double SampleRate);

/// <summary>A node of an audio graph, such as "Oscillator" or "Gain".</summary>
public sealed record AudioNodeInfo(string NodeId, string ContextId, string NodeType);

/// <summary>A connection between two nodes of a graph.</summary>
public sealed record AudioNodeConnection(string ContextId, string SourceId, string DestinationId);

/// <summary>Measurements of a running audio context.</summary>
/// <param name="CurrentTime">The context's clock in seconds.</param>
/// <param name="RenderCapacity">The share of the available time that rendering takes.</param>
/// <param name="CallbackIntervalMean">Seconds between audio callbacks.</param>
/// <param name="CallbackIntervalVariance">Variance of the above.</param>
public sealed record AudioRealtimeData(double CurrentTime, double RenderCapacity, double CallbackIntervalMean, double CallbackIntervalVariance);

/// <summary>
/// Inspects the page's Web Audio graphs. Call <see cref="EnableAsync"/> first: contexts that exist then are reported,
/// but the nodes and connections made before it are not.
/// </summary>
public sealed class WebAudio
{
    private readonly Page _page;
    private readonly object _sync = new();
    private readonly Dictionary<string, AudioContextInfo> _contexts = new();
    private readonly Dictionary<string, AudioNodeInfo> _nodes = new();
    private readonly HashSet<AudioNodeConnection> _connections = new();
    private bool _enabled;

    internal WebAudio(Page page) => _page = page;

    public async Task EnableAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_enabled)
            {
                _page.Session.EventReceived += OnEvent;
                _enabled = true;
            }
        }

        await _page.Session.SendAsync("WebAudio.enable", null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The audio contexts.</summary>
    public IReadOnlyList<AudioContextInfo> Contexts
    {
        get
        {
            lock (_sync)
            {
                return _contexts.Values.ToArray();
            }
        }
    }

    /// <summary>The nodes of all graphs.</summary>
    public IReadOnlyList<AudioNodeInfo> Nodes
    {
        get
        {
            lock (_sync)
            {
                return _nodes.Values.ToArray();
            }
        }
    }

    /// <summary>The connections between nodes.</summary>
    public IReadOnlyList<AudioNodeConnection> Connections
    {
        get
        {
            lock (_sync)
            {
                return _connections.ToArray();
            }
        }
    }

    /// <summary>Current measurements of a realtime context.</summary>
    public async Task<AudioRealtimeData> RealtimeDataAsync(string contextId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(contextId);
        var result = await _page.Session.SendAsync("WebAudio.getRealtimeData", new { contextId }, cancellationToken).ConfigureAwait(false);
        var data = result.GetProperty("realtimeData");
        return new AudioRealtimeData(
            data.GetProperty("currentTime").GetDouble(),
            data.GetProperty("renderCapacity").GetDouble(),
            data.GetProperty("callbackIntervalMean").GetDouble(),
            data.GetProperty("callbackIntervalVariance").GetDouble());
    }

    private void OnEvent(string method, JsonElement parameters)
    {
        if (!method.StartsWith("WebAudio.", StringComparison.Ordinal))
        {
            return;
        }

        string Text(string name) => parameters.GetProperty(name).GetString()!;
        lock (_sync)
        {
            switch (method["WebAudio.".Length..])
            {
                case "contextCreated" or "contextChanged":
                    var context = parameters.GetProperty("context");
                    var info = new AudioContextInfo(
                        context.GetProperty("contextId").GetString()!,
                        context.GetProperty("contextType").GetString()!,
                        context.GetProperty("contextState").GetString()!,
                        context.GetProperty("sampleRate").GetDouble());
                    _contexts[info.ContextId] = info;
                    break;
                case "contextWillBeDestroyed":
                    var destroyed = Text("contextId");
                    _contexts.Remove(destroyed);
                    foreach (var node in _nodes.Values.Where(n => n.ContextId == destroyed).ToArray())
                    {
                        _nodes.Remove(node.NodeId);
                    }

                    _connections.RemoveWhere(c => c.ContextId == destroyed);
                    break;
                case "audioNodeCreated":
                    var created = parameters.GetProperty("node");
                    var added = new AudioNodeInfo(
                        created.GetProperty("nodeId").GetString()!,
                        created.GetProperty("contextId").GetString()!,
                        created.GetProperty("nodeType").GetString()!);
                    _nodes[added.NodeId] = added;
                    break;
                case "audioNodeWillBeDestroyed":
                    var gone = Text("nodeId");
                    _nodes.Remove(gone);
                    _connections.RemoveWhere(c => c.SourceId == gone || c.DestinationId == gone);
                    break;
                case "nodesConnected":
                    _connections.Add(new AudioNodeConnection(Text("contextId"), Text("sourceId"), Text("destinationId")));
                    break;
                case "nodesDisconnected":
                    // An empty destination means all of the source's connections.
                    var (source, destination) = (Text("sourceId"), Text("destinationId"));
                    _connections.RemoveWhere(c => c.SourceId == source && (destination.Length == 0 || c.DestinationId == destination));
                    break;
            }
        }
    }
}
