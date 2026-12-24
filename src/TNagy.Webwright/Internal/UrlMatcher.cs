using System.Text;
using System.Text.RegularExpressions;

namespace TNagy.Webwright.Internal;

/// <summary>Matches URLs against a glob, a regular expression or a predicate.</summary>
internal sealed class UrlMatcher
{
    private readonly Func<string, bool> _matches;

    private UrlMatcher(object source, Func<string, bool> matches, string description)
    {
        Source = source;
        _matches = matches;
        Description = description;
    }

    /// <summary>What the matcher was made from; matchers of equal sources are the same for unrouting.</summary>
    public object Source { get; }

    public string Description { get; }

    public bool Matches(string url) => _matches(url);

    public static UrlMatcher From(string glob)
    {
        ArgumentException.ThrowIfNullOrEmpty(glob);
        var regex = GlobToRegex(glob);
        return new UrlMatcher(glob, regex.IsMatch, $"\"{glob}\"");
    }

    public static UrlMatcher From(Regex regex)
    {
        ArgumentNullException.ThrowIfNull(regex);
        return new UrlMatcher(regex, regex.IsMatch, $"/{regex}/");
    }

    public static UrlMatcher From(Func<string, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return new UrlMatcher(predicate, predicate, "predicate");
    }

    /// <summary>
    /// <c>**</c> matches any characters, <c>*</c> any characters except <c>/</c>, <c>{a,b}</c> either alternative.
    /// Everything else, <c>?</c> included, is literal. The whole URL must match.
    /// </summary>
    internal static Regex GlobToRegex(string glob)
    {
        var pattern = new StringBuilder("^");
        var group = false;
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            if (c == '\\' && i + 1 < glob.Length)
            {
                pattern.Append(Regex.Escape(glob[++i].ToString()));
            }
            else if (c == '*')
            {
                var stars = 1;
                while (i + 1 < glob.Length && glob[i + 1] == '*')
                {
                    stars++;
                    i++;
                }

                pattern.Append(stars > 1 ? ".*" : "[^/]*");
            }
            else if (c == '{' && !group)
            {
                group = true;
                pattern.Append("(?:");
            }
            else if (c == '}' && group)
            {
                group = false;
                pattern.Append(')');
            }
            else if (c == ',' && group)
            {
                pattern.Append('|');
            }
            else
            {
                pattern.Append(Regex.Escape(c.ToString()));
            }
        }

        return new Regex(pattern.Append('$').ToString(), RegexOptions.CultureInvariant);
    }
}
