using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Whether an aria snapshot is the default tree or the AI-optimized one.</summary>
public enum AriaSnapshotMode
{
    /// <summary>The tree of roles, names and states.</summary>
    Default,

    /// <summary>The tree with an element reference, such as [ref=e2], on each node. Use the references with <see cref="Page.GetByRef"/>.</summary>
    Ai,
}

/// <summary>Options for <see cref="Locator.AriaSnapshotJSONAsync"/>.</summary>
public sealed class LocatorAriaSnapshotJSONOptions
{
    /// <summary>Adds each element's bounding box. Not supported by this library.</summary>
    public bool? Boxes { get; set; }

    /// <summary>Limits how deep the tree goes; 1 keeps only the top-level nodes.</summary>
    public int? Depth { get; set; }

    /// <summary>The snapshot mode. <see cref="AriaSnapshotMode.Ai"/> adds element references.</summary>
    public AriaSnapshotMode? Mode { get; set; }

    /// <summary>Maximum time in milliseconds.</summary>
    public double? Timeout { get; set; }
}

/// <summary>Options for <see cref="Page.AriaSnapshotJSONAsync"/>.</summary>
public sealed class PageAriaSnapshotJSONOptions
{
    /// <summary>Adds each element's bounding box. Not supported by this library.</summary>
    public bool? Boxes { get; set; }

    /// <summary>Limits how deep the tree goes; 1 keeps only the top-level nodes.</summary>
    public int? Depth { get; set; }

    /// <summary>The snapshot mode. <see cref="AriaSnapshotMode.Ai"/> adds element references.</summary>
    public AriaSnapshotMode? Mode { get; set; }

    /// <summary>Maximum time in milliseconds.</summary>
    public double? Timeout { get; set; }
}

public sealed partial class Locator
{
    /// <summary>
    /// The ARIA snapshot of the element as JSON: a list of nodes with <c>role</c>, <c>name</c>, state flags such as
    /// <c>checked</c> and <c>level</c>, and <c>children</c>. The same tree as <see cref="AriaSnapshotAsync(double?, System.Threading.CancellationToken)"/>.
    /// </summary>
    public Task<string> AriaSnapshotJSONAsync(LocatorAriaSnapshotJSONOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new LocatorAriaSnapshotJSONOptions();
        if (options.Boxes == true)
        {
            throw new NotSupportedException("Bounding boxes are not included in aria snapshots by this library.");
        }

        return PerformAsync("aria snapshot", options.Timeout, null, async (el, ct) =>
        {
            var nodes = await el.CallValueAsync<List<AriaNode>>(AriaJson.AriaScript(options.Mode ?? AriaSnapshotMode.Default), ct).ConfigureAwait(false);
            var tree = AriaJson.Convert(nodes ?? new List<AriaNode>(), options.Depth, 1);
            return Attempt<string>.Done(JsonSerializer.Serialize(tree, Json.Options));
        }, cancellationToken);
    }
}

/// <summary>Turns the aria tree into the JSON form of <see cref="Locator.AriaSnapshotJSONAsync"/>.</summary>
internal static class AriaJson
{
    // The in-page snapshot; the AI mode also assigns element references.
    public static string AriaScript(AriaSnapshotMode mode) => mode == AriaSnapshotMode.Ai
        ? "function(){ return window.__webwright.ariaSnapshot(this, true); }"
        : "function(){ return window.__webwright.ariaSnapshot(this); }";

    private static readonly HashSet<string> Flags = new(StringComparer.Ordinal)
    {
        "checked", "disabled", "expanded", "pressed", "selected",
    };

    public static List<Dictionary<string, object?>> Convert(IEnumerable<AriaNode> nodes, int? depth, int level)
    {
        var list = new List<Dictionary<string, object?>>();
        foreach (var node in nodes)
        {
            var json = new Dictionary<string, object?> { ["role"] = node.Role };
            if (node.Ref is not null)
            {
                json["ref"] = node.Ref;
            }

            if (!string.IsNullOrEmpty(node.Name))
            {
                json["name"] = node.Name;
            }

            foreach (var (key, value) in node.Attributes)
            {
                if (key == "level" && int.TryParse(value, out var number))
                {
                    json["level"] = number;
                }
                else if (Flags.Contains(key))
                {
                    json[key] = value == "true";
                }
                else
                {
                    json[key] = value;
                }
            }

            if (node.Children.Count > 0 && (depth is null || level < depth))
            {
                json["children"] = Convert(node.Children, depth, level + 1);
            }

            list.Add(json);
        }

        return list;
    }
}
