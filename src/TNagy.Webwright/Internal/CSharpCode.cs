using System.Globalization;
using System.Text;

namespace TNagy.Webwright.Internal;

/// <summary>Writes C# source. Everything that comes from a page goes through <see cref="Literal"/>.</summary>
internal static class CSharpCode
{
    public static string Literal(string value)
    {
        var text = new StringBuilder("\"");
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': text.Append("\\\""); break;
                case '\\': text.Append("\\\\"); break;
                case '\n': text.Append("\\n"); break;
                case '\r': text.Append("\\r"); break;
                case '\t': text.Append("\\t"); break;
                default:
                    // Control characters, the line separators that would end a literal, and lone surrogates.
                    if (char.IsControl(c) || c is '\u2028' or '\u2029' || char.IsSurrogate(c))
                    {
                        text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        text.Append(c);
                    }

                    break;
            }
        }

        return text.Append('"').ToString();
    }

    /// <summary>Text that can follow // without leaving the comment.</summary>
    public static string Comment(string value) => Literal(value)[1..^1];

    /// <summary>The expression that builds the locator of <paramref name="steps"/> from the variable <paramref name="root"/>.</summary>
    public static string Locator(string root, IReadOnlyList<LocatorStep> steps)
    {
        var code = new StringBuilder(root);
        var onPage = true;
        foreach (var step in steps)
        {
            var exact = step.Exact ? ", exact: true" : string.Empty;
            code.Append(step.Kind switch
            {
                "css" or "xpath" => $".{(onPage ? "Locator" : "Locate")}({Literal(step.Kind == "xpath" ? "xpath=" + step.Value : step.Value!)})",
                "role" => step.Name is null
                    ? $".GetByRole({Literal(step.Role!)})"
                    : $".GetByRole({Literal(step.Role!)}, new() {{ Name = {Literal(step.Name)}{(step.Exact ? ", Exact = true" : string.Empty)} }})",
                "text" => $".GetByText({Literal(step.Value!)}{exact})",
                "label" => $".GetByLabel({Literal(step.Value!)}{exact})",
                "placeholder" => $".GetByPlaceholder({Literal(step.Value!)}{exact})",
                "alt" => $".GetByAltText({Literal(step.Value!)}{exact})",
                "title" => $".GetByTitle({Literal(step.Value!)}{exact})",
                "testid" => $".GetByTestId({Literal(step.Value!)})",
                "nth" => $".Nth({step.Index.ToString(CultureInfo.InvariantCulture)})",
                LocatorStep.ContentFrameKind => ".ContentFrame",
                _ => throw new WebwrightException($"Cannot write code for a \"{step.Kind}\" step."),
            });

            // A frame locator has Locator, like a page; a locator has Locate.
            onPage = step.Kind == LocatorStep.ContentFrameKind;
        }

        return code.ToString();
    }
}
