using System.Text.Json;
using System.Text.Json.Serialization;

namespace TNagy.Webwright.Internal;

internal static class Json
{
    /// <summary>camelCase names and omitted nulls, matching the Chrome DevTools Protocol wire format.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    public static T? ValueOf<T>(JsonElement remoteObject)
    {
        // NaN, Infinity, -0 and BigInt have no JSON form.
        if (remoteObject.TryGetProperty("unserializableValue", out var raw) && raw.GetString() is { } text)
        {
            var json = text == "-0" ? text : text.EndsWith('n') ? text[..^1] : $"\"{text}\"";
            return JsonSerializer.Deserialize<T>(json, Script.ValueOptions);
        }

        if (!remoteObject.TryGetProperty("value", out var value))
        {
            return default;
        }

        return value.Deserialize<T>(Options);
    }
}
