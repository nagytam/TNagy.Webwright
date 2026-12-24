using System.Text.Json;

namespace TNagy.Webwright.Internal;

/// <summary>Header dictionaries with case-insensitive names.</summary>
internal static class HttpHeaders
{
    public static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public static Dictionary<string, string> Parse(JsonElement headers)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in headers.EnumerateObject())
        {
            // HTTP/2 pseudo headers are not headers.
            if (!header.Name.StartsWith(':'))
            {
                result[header.Name] = header.Value.GetString() ?? string.Empty;
            }
        }

        return result;
    }

    public static Dictionary<string, string> Merge(IReadOnlyDictionary<string, string> first, IReadOnlyDictionary<string, string> second)
    {
        var result = new Dictionary<string, string>(first, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in second)
        {
            result[name] = value;
        }

        return result;
    }

    /// <summary>The protocol's header list, with one entry per Set-Cookie value.</summary>
    public static List<object> ToEntries(IEnumerable<KeyValuePair<string, string>> headers)
    {
        var result = new List<object>();
        foreach (var (name, value) in headers)
        {
            foreach (var line in value.Split('\n'))
            {
                result.Add(new { name, value = line });
            }
        }

        return result;
    }
}
