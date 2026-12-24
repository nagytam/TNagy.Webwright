using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sharpwright.Internal;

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
        if (!remoteObject.TryGetProperty("value", out var value))
        {
            return default;
        }

        return value.Deserialize<T>(Options);
    }
}
