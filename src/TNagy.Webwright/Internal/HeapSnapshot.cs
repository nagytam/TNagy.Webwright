using System.Text.Json;

namespace TNagy.Webwright.Internal;

/// <summary>The nodes of a .heapsnapshot file, read in one pass without building a document of it.</summary>
internal sealed class HeapSnapshot
{
    private HeapSnapshot(List<Node> nodes, List<string> strings, string[] typeNames)
    {
        Nodes = nodes;
        Strings = strings;
        TypeNames = typeNames;
    }

    /// <summary>One object. <c>Type</c> indexes <see cref="TypeNames"/> and <c>Name</c> indexes <see cref="Strings"/>.</summary>
    public readonly record struct Node(int Type, int Name, long Id, long Size, int Detachedness);

    public List<Node> Nodes { get; }

    public List<string> Strings { get; }

    public string[] TypeNames { get; }

    public static HeapSnapshot Read(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var reader = new Utf8JsonReader(File.ReadAllBytes(path));
        var nodes = new List<Node>();
        var strings = new List<string>();
        string[] fields = [];
        string[] typeNames = [];

        Next(ref reader, JsonTokenType.StartObject);
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (reader.ValueTextEquals("snapshot"u8))
            {
                reader.Read();
                using var header = JsonDocument.ParseValue(ref reader);
                var meta = header.RootElement.GetProperty("meta");
                fields = meta.GetProperty("node_fields").EnumerateArray().Select(f => f.GetString()!).ToArray();
                typeNames = meta.GetProperty("node_types")[0].EnumerateArray().Select(t => t.GetString()!).ToArray();
                if (header.RootElement.TryGetProperty("node_count", out var count))
                {
                    nodes.Capacity = count.GetInt32();
                }
            }
            else if (reader.ValueTextEquals("nodes"u8))
            {
                ReadNodes(ref reader, fields, nodes);
            }
            else if (reader.ValueTextEquals("strings"u8))
            {
                Next(ref reader, JsonTokenType.StartArray);
                while (reader.Read() && reader.TokenType == JsonTokenType.String)
                {
                    strings.Add(reader.GetString()!);
                }
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        return new HeapSnapshot(nodes, strings, typeNames);
    }

    // The nodes are one flat array of numbers, as many per node as there are fields.
    private static void ReadNodes(ref Utf8JsonReader reader, string[] fields, List<Node> nodes)
    {
        var type = Array.IndexOf(fields, "type");
        var name = Array.IndexOf(fields, "name");
        var id = Array.IndexOf(fields, "id");
        var size = Array.IndexOf(fields, "self_size");
        var detachedness = Array.IndexOf(fields, "detachedness");
        if (type < 0 || name < 0 || id < 0 || size < 0)
        {
            throw new WebwrightException("This is not a heap snapshot: its nodes lack the expected fields.");
        }

        Span<long> values = stackalloc long[fields.Length];
        var filled = 0;
        Next(ref reader, JsonTokenType.StartArray);
        while (reader.Read() && reader.TokenType == JsonTokenType.Number)
        {
            values[filled++] = reader.GetInt64();
            if (filled == values.Length)
            {
                nodes.Add(new Node(
                    (int)values[type], (int)values[name], values[id], values[size], detachedness < 0 ? 0 : (int)values[detachedness]));
                filled = 0;
            }
        }
    }

    private static void Next(ref Utf8JsonReader reader, JsonTokenType expected)
    {
        if (!reader.Read() || reader.TokenType != expected)
        {
            throw new WebwrightException("This is not a heap snapshot.");
        }
    }
}
