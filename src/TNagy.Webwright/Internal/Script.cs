using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright.Internal;

/// <summary>Passing arguments to page functions, JavaScript object handles among them.</summary>
internal static class Script
{
    private const string Placeholder = "__webwright_handle";

    private const string Revive = """
const revive = (v) => Array.isArray(v) ? v.map(revive)
  : v === null || typeof v !== 'object' ? v
  : '__webwright_handle' in v ? handles[v.__webwright_handle]
  : Object.fromEntries(Object.entries(v).map(([k, x]) => [k, revive(x)]));
""";

    /// <summary>For values sent into the page: camelCase names, and nulls kept.</summary>
    public static readonly JsonSerializerOptions ValueOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>An anonymous function at the start of a script would be read as a statement without a name.</summary>
    public static string AsExpression(string expression) =>
        Regex.IsMatch(expression, @"^\s*(async\s+)?function\s*\*?\s*\(") ? $"({expression.TrimEnd().TrimEnd(';')}\n)" : expression;

    /// <summary>
    /// The truthiness of an expression, for waiting on it. As with evaluation, a function is called; a promise is
    /// awaited.
    /// </summary>
    public static string AsPredicate(string expression) =>
        $"(async () => {{ const v = (\n{expression.TrimEnd().TrimEnd(';')}\n); return !!(await (typeof v === 'function' ? v() : v)); }})()";

    public static bool IsFunction(JsonElement remote) =>
        remote.TryGetProperty("type", out var type) && type.GetString() == "function";

    /// <summary>
    /// Calls a function with <c>this</c> bound to the object <paramref name="targetId"/>. A null
    /// <paramref name="function"/> calls the object itself.
    /// </summary>
    public static async Task<JsonElement> CallAsync(
        CdpSession session, string targetId, string? function, IReadOnlyList<object?> arguments, bool returnByValue, CancellationToken cancellationToken)
    {
        var handles = new List<JSHandle>();
        var options = new JsonSerializerOptions(ValueOptions);
        options.Converters.Add(new HandleConverter(session, handles));
        var values = JsonSerializer.SerializeToElement(arguments, options);

        var call = function is null ? "this(...revive(values))" : $"({function.TrimEnd().TrimEnd(';')}\n).apply(this, revive(values))";
        var declaration = $"function(values, ...handles) {{\n{Revive}\nreturn {call};\n}}";
        object?[] encoded = [new { value = values }, .. handles.Select(h => (object)new { objectId = h.ObjectId })];
        var response = await session.SendAsync(
            "Runtime.callFunctionOn",
            new { objectId = targetId, functionDeclaration = declaration, arguments = encoded, returnByValue, awaitPromise = true, userGesture = true },
            cancellationToken).ConfigureAwait(false);
        if (response.TryGetProperty("exceptionDetails", out var details))
        {
            throw new EvaluationException(Page.DescribeException(details));
        }

        return response.GetProperty("result").Clone();
    }

    /// <summary>
    /// The rest of an evaluation whose expression was evaluated to <paramref name="evaluated"/> by reference:
    /// a function is called with <paramref name="argument"/>, anything else is the result.
    /// </summary>
    public static async Task<JsonElement> CompleteAsync(
        CdpSession session, JsonElement evaluated, object? argument, bool returnByValue, CancellationToken cancellationToken)
    {
        var isFunction = IsFunction(evaluated);
        if (!evaluated.TryGetProperty("objectId", out var id) || (!isFunction && !returnByValue))
        {
            return evaluated;
        }

        var objectId = id.GetString()!;
        try
        {
            return isFunction
                ? await CallAsync(session, objectId, null, [argument], returnByValue, cancellationToken).ConfigureAwait(false)
                : await CallAsync(session, objectId, "function() { return this; }", [], returnByValue: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await ReleaseAsync(session, objectId).ConfigureAwait(false);
        }
    }

    public static async Task ReleaseAsync(CdpSession session, string objectId)
    {
        try
        {
            await session.SendAsync("Runtime.releaseObject", new { objectId }).ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The document that owned the object is gone.
        }
    }

    private sealed class HandleConverter(CdpSession session, List<JSHandle> handles) : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) => typeof(JSHandle).IsAssignableFrom(typeToConvert);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert), session, handles)!;

        private sealed class Converter<T>(CdpSession session, List<JSHandle> handles) : JsonConverter<T>
            where T : JSHandle
        {
            public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
                throw new NotSupportedException("Handles cannot be read from JSON.");

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
            {
                if (value.ObjectId is null)
                {
                    // A primitive: passed by value.
                    if (value.Remote.TryGetProperty("value", out var primitive))
                    {
                        primitive.WriteTo(writer);
                    }
                    else
                    {
                        writer.WriteNullValue();
                    }

                    return;
                }

                if (value.Session != session)
                {
                    throw new ArgumentException("A handle can only be passed to the frame or worker it came from.");
                }

                writer.WriteStartObject();
                writer.WriteNumber(Placeholder, handles.Count);
                writer.WriteEndObject();
                handles.Add(value);
            }
        }
    }
}
