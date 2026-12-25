using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TNagy.Webwright.Internal;

internal static class Json
{
    /// <summary>UTF-8 text without its byte order mark, if it has one.</summary>
    public static string TextOf(ReadOnlySpan<byte> utf8) => Encoding.UTF8.GetString(WithoutMark(utf8));

    public static T? Deserialize<T>(ReadOnlySpan<byte> utf8) => JsonSerializer.Deserialize<T>(WithoutMark(utf8), Options);

    private static ReadOnlySpan<byte> WithoutMark(ReadOnlySpan<byte> utf8) =>
        utf8.StartsWith(Encoding.UTF8.Preamble) ? utf8[Encoding.UTF8.Preamble.Length..] : utf8;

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
