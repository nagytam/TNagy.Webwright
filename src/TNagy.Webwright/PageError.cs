using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>An exception that JavaScript did not catch, including unhandled promise rejections.</summary>
/// <param name="Name">The error class, such as "TypeError"; empty when something other than an object was thrown.</param>
/// <param name="Message">The error message, or the thrown value.</param>
/// <param name="Stack">The stack trace, when the thrown value has one.</param>
public sealed record PageError(string Name, string Message, string? Stack)
{
    /// <summary>The stack when there is one, otherwise "Name: Message". This is what <see cref="Page.PageError"/> passes.</summary>
    public override string ToString() => Stack ?? (Name.Length == 0 ? Message : $"{Name}: {Message}");

    internal static PageError Parse(JsonElement parameters)
    {
        var details = parameters.GetProperty("exceptionDetails");
        if (!details.TryGetProperty("exception", out var exception))
        {
            return new PageError(string.Empty, details.GetProperty("text").GetString() ?? string.Empty, null);
        }

        if (!exception.TryGetProperty("className", out var className))
        {
            var thrown = exception.TryGetProperty("value", out var value)
                ? value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText()
                : exception.TryGetProperty("description", out var text) ? text.GetString()! : "undefined";
            return new PageError(string.Empty, thrown, null);
        }

        var name = className.GetString() ?? string.Empty;
        var description = exception.TryGetProperty("description", out var d) ? d.GetString() ?? name : name;

        // The description is "Name: message" followed by the stack lines.
        var stackStart = description.IndexOf("\n    at ", StringComparison.Ordinal);
        var head = stackStart < 0 ? description : description[..stackStart];
        var colon = head.IndexOf(": ", StringComparison.Ordinal);
        return colon < 0
            ? new PageError(name, head == name ? string.Empty : head, description)
            : new PageError(head[..colon], head[(colon + 2)..], description);
    }
}
