using TNagy.Webwright.Internal.Cdp;
using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>A node of the accessibility tree, as computed by the browser.</summary>
public sealed class AccessibilityNode
{
    public AccessibilityNode(string role, string name, string? value, bool ignored, IReadOnlyList<AccessibilityNode> children)
    {
        Role = role;
        Name = name;
        Value = value;
        Ignored = ignored;
        Children = children;
    }

    /// <summary>The ARIA role, e.g. "button", "heading", "link", "StaticText".</summary>
    public string Role { get; }

    /// <summary>The computed accessible name.</summary>
    public string Name { get; }

    public string? Value { get; }

    /// <summary>True when the browser excludes this node from assistive technology.</summary>
    public bool Ignored { get; }

    public IReadOnlyList<AccessibilityNode> Children { get; }

    /// <summary>This node followed by all of its descendants, depth first.</summary>
    public IEnumerable<AccessibilityNode> Descendants()
    {
        yield return this;
        foreach (var child in Children)
        {
            foreach (var node in child.Descendants())
            {
                yield return node;
            }
        }
    }

    /// <summary>First non-ignored node with the given role, and name when provided (exact match).</summary>
    public AccessibilityNode? Find(string role, string? name = null) =>
        Descendants().FirstOrDefault(n => !n.Ignored && n.Role == role && (name is null || n.Name == name));
}

/// <summary>Reads accessibility trees from the browser's Accessibility domain.</summary>
public sealed partial class AccessibilityInspector
{
    private readonly Page _page;

    internal AccessibilityInspector(Page page) => _page = page;

    /// <summary>The full accessibility tree of the page, rooted at the document.</summary>
    public async Task<AccessibilityNode?> SnapshotAsync(CancellationToken cancellationToken = default)
    {
        var response = await _page.Session.SendAsync("Accessibility.getFullAXTree", null, cancellationToken).ConfigureAwait(false);
        return BuildTree(response.GetProperty("nodes"));
    }

    /// <summary>Builds the tree from a raw node array. The first node is the root. Exposed for unit tests.</summary>
    internal static AccessibilityNode? BuildTree(JsonElement nodes)
    {
        var byId = new Dictionary<string, JsonElement>();
        foreach (var node in nodes.EnumerateArray())
        {
            byId[node.GetProperty("nodeId").GetString() ?? string.Empty] = node;
        }

        if (byId.Count == 0 || nodes.GetArrayLength() == 0)
        {
            return null;
        }

        var root = nodes[0].GetProperty("nodeId").GetString()!;
        return Build(root, byId, new HashSet<string>());
    }

    private static AccessibilityNode? Build(string id, Dictionary<string, JsonElement> byId, HashSet<string> visiting)
    {
        if (!byId.TryGetValue(id, out var raw) || !visiting.Add(id))
        {
            return null;
        }

        var children = new List<AccessibilityNode>();
        if (raw.TryGetProperty("childIds", out var childIds))
        {
            foreach (var childId in childIds.EnumerateArray())
            {
                var child = Build(childId.GetString() ?? string.Empty, byId, visiting);
                if (child is not null)
                {
                    children.Add(child);
                }
            }
        }

        visiting.Remove(id);
        return new AccessibilityNode(
            Value(raw, "role") ?? string.Empty,
            Value(raw, "name") ?? string.Empty,
            Value(raw, "value"),
            raw.TryGetProperty("ignored", out var ignored) && ignored.GetBoolean(),
            children);
    }

    private static string? Value(JsonElement node, string property)
    {
        if (!node.TryGetProperty(property, out var wrapper) || !wrapper.TryGetProperty("value", out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
    }

    /// <summary>Accessible role and name of one element, read through DOM.describeNode and Accessibility.getPartialAXTree.</summary>
    internal static async Task<(string? Role, string? Name, string? Description)> DescribeElementAsync(CdpSession session, string objectId, CancellationToken cancellationToken)
    {
        await session.SendAsync("DOM.enable", null, cancellationToken).ConfigureAwait(false);
        var described = await session.SendAsync("DOM.describeNode", new { objectId }, cancellationToken).ConfigureAwait(false);
        var backendNodeId = described.GetProperty("node").GetProperty("backendNodeId").GetInt32();
        var partial = await session.SendAsync(
            "Accessibility.getPartialAXTree",
            new { backendNodeId, fetchRelatives = false },
            cancellationToken).ConfigureAwait(false);
        var nodes = partial.GetProperty("nodes");
        if (nodes.GetArrayLength() == 0)
        {
            return (null, null, null);
        }

        var node = nodes[0];
        return (Value(node, "role"), Value(node, "name"), Value(node, "description"));
    }
}
