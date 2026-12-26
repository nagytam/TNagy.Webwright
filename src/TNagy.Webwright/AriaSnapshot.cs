using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace TNagy.Webwright.Internal;

/// <summary>One node of an ARIA snapshot, as read from the page or parsed from a template.</summary>
internal sealed class AriaNode
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>Template only: a regular expression the name must match, instead of <see cref="Name"/>.</summary>
    public Regex? NamePattern { get; set; }

    [JsonPropertyName("attrs")]
    public Dictionary<string, string> Attributes { get; set; } = new();

    [JsonPropertyName("children")]
    public List<AriaNode> Children { get; set; } = new();

    /// <summary>The element reference of the AI snapshot mode, such as "e2". Null in the default mode.</summary>
    [JsonPropertyName("ref")]
    public string? Ref { get; set; }
}

/// <summary>
/// The text form of an ARIA snapshot and the matching of a template against it. A template has the same shape as a
/// snapshot and may leave out nodes: its children must appear in the snapshot in the same order, not necessarily next to each other.
/// Names may be written as <c>/regex/</c>; attributes that a template lists must be equal, others are ignored.
/// </summary>
internal static class AriaSnapshot
{
    private static readonly Regex Line = new(
        @"^(?<indent> *)- (?<role>[a-z][a-z0-9-]*)(?: (?<name>""(?:[^""\\]|\\.)*""|/[^/]*/))?(?<attrs>(?: ?\[[a-z]+(?:=[^\]]*)?\])*)\s*$",
        RegexOptions.CultureInvariant);

    private static readonly Regex Attribute = new(@"\[(?<key>[a-z]+)(?:=(?<value>[^\]]*))?\]", RegexOptions.CultureInvariant);

    public static string Format(IEnumerable<AriaNode> nodes)
    {
        var text = new StringBuilder();
        foreach (var node in nodes)
        {
            Write(text, node, 0);
        }

        return text.ToString().TrimEnd('\n');
    }

    private static void Write(StringBuilder text, AriaNode node, int depth)
    {
        text.Append(' ', depth * 2).Append("- ").Append(node.Role);
        if (!string.IsNullOrEmpty(node.Name))
        {
            text.Append(" \"").Append(node.Name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)).Append('"');
        }
        if (node.Ref is not null)
        {
            text.Append(" [ref=").Append(node.Ref).Append(']');
        }

        foreach (var (key, value) in node.Attributes.OrderBy(a => a.Key, StringComparer.Ordinal))
        {
            text.Append(" [").Append(key).Append('=').Append(value).Append(']');
        }

        text.Append('\n');
        foreach (var child in node.Children)
        {
            Write(text, child, depth + 1);
        }
    }

    /// <summary>Parses a template. Throws <see cref="ArgumentException"/> on a line that is not a snapshot line.</summary>
    public static List<AriaNode> Parse(string template)
    {
        ArgumentNullException.ThrowIfNull(template);
        var roots = new List<AriaNode>();
        var open = new List<(int Depth, AriaNode Node)>();
        var number = 0;
        foreach (var raw in template.Split('\n'))
        {
            number++;
            var text = raw.TrimEnd('\r');
            if (text.Trim().Length == 0)
            {
                continue;
            }

            var match = Line.Match(text);
            if (!match.Success)
            {
                throw new ArgumentException($"Line {number} is not an ARIA snapshot line: \"{text.Trim()}\". Expected a form like - button \"Save\" [disabled].", nameof(template));
            }

            var depth = match.Groups["indent"].Length;
            if (depth % 2 != 0)
            {
                throw new ArgumentException($"Line {number} is indented by an odd number of spaces. Indent children by two spaces.", nameof(template));
            }

            var node = new AriaNode { Role = match.Groups["role"].Value };
            if (match.Groups["name"].Success)
            {
                var name = match.Groups["name"].Value;
                if (name[0] == '/')
                {
                    node.NamePattern = new Regex(name[1..^1], RegexOptions.CultureInvariant);
                }
                else
                {
                    node.Name = Unescape(name[1..^1]);
                }
            }

            foreach (Match attribute in Attribute.Matches(match.Groups["attrs"].Value))
            {
                node.Attributes[attribute.Groups["key"].Value] = attribute.Groups["value"].Success ? attribute.Groups["value"].Value : "true";
            }

            while (open.Count > 0 && open[^1].Depth >= depth)
            {
                open.RemoveAt(open.Count - 1);
            }

            if (open.Count == 0)
            {
                if (depth != 0)
                {
                    throw new ArgumentException($"Line {number} is indented but has no parent.", nameof(template));
                }

                roots.Add(node);
            }
            else if (depth == open[^1].Depth + 2)
            {
                open[^1].Node.Children.Add(node);
            }
            else
            {
                throw new ArgumentException($"Line {number} is indented by more than one level at a time.", nameof(template));
            }

            open.Add((depth, node));
        }

        return roots;
    }

    /// <summary>Whether every node of the template is found in the snapshot, in order, with its children.</summary>
    public static bool Matches(IReadOnlyList<AriaNode> expected, IReadOnlyList<AriaNode> actual)
    {
        var next = 0;
        foreach (var wanted in expected)
        {
            var found = false;
            for (; next < actual.Count; next++)
            {
                if (MatchNode(wanted, actual[next]))
                {
                    found = true;
                    next++;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchNode(AriaNode wanted, AriaNode actual) =>
        wanted.Role == actual.Role
        && NameMatches(wanted, actual.Name ?? string.Empty)
        && wanted.Attributes.All(a => actual.Attributes.TryGetValue(a.Key, out var value) && value == a.Value)
        && Matches(wanted.Children, actual.Children);

    private static bool NameMatches(AriaNode wanted, string actual) =>
        wanted.NamePattern is { } pattern ? pattern.IsMatch(actual) : wanted.Name is null || wanted.Name == actual;

    private static string Unescape(string quoted) => Regex.Replace(quoted, @"\\(.)", "$1", RegexOptions.CultureInvariant);
}
