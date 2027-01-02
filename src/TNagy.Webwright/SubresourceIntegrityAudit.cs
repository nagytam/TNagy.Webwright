using System.Text.RegularExpressions;

namespace TNagy.Webwright;

/// <summary>A rule checked by <see cref="SubresourceIntegrityAudit"/>.</summary>
public enum SubresourceIntegrityRule
{
    /// <summary>A checked script or stylesheet is loaded without an <c>integrity</c> attribute.</summary>
    MissingIntegrity,

    /// <summary>The <c>integrity</c> attribute holds no SHA-256, SHA-384 or SHA-512 hash in valid base64.</summary>
    MalformedIntegrity,

    /// <summary>
    /// The element has an <c>integrity</c> attribute but no <c>crossorigin</c> attribute, so a cross-origin resource is
    /// blocked by the browser.
    /// </summary>
    IntegrityWithoutCrossorigin,
}

/// <summary>One element that loads a script or stylesheet and breaks the rule.</summary>
public sealed record SubresourceIntegrityViolation(SubresourceIntegrityRule Rule, string Element, string Url, string Message);

/// <summary>A script or stylesheet element on the page, as the DOM holds it.</summary>
public sealed record SubresourceElement(string Element, string Url, string? Integrity, string? CrossOrigin);

/// <summary>The result of <see cref="SubresourceIntegrityAudit.Evaluate"/> or <see cref="SecurityMonitor.SubresourceIntegrityAsync"/>.</summary>
public sealed record SubresourceIntegrityReport(IReadOnlyList<SubresourceIntegrityViolation> Violations, int ElementsChecked)
{
    public bool Passed => Violations.Count == 0;

    public override string ToString() => Passed
        ? $"No integrity problems in {ElementsChecked} script and stylesheet element(s)."
        : string.Join(Environment.NewLine, Violations.Select(v => $"{v.Rule}: <{v.Element}> {v.Url}: {v.Message}"));
}

/// <summary>Which elements <see cref="SubresourceIntegrityAudit"/> checks.</summary>
public sealed class SubresourceIntegrityOptions
{
    /// <summary>
    /// The site's host, used to tell first-party from third-party resources. An entry also covers its subdomains. When not
    /// set, the host of the page's current URL is used.
    /// </summary>
    public string? SiteHost { get; init; }

    /// <summary>
    /// Also require integrity on first-party scripts and stylesheets. Off by default: a site's own files are often
    /// changed by its own build, so pinning them is a choice for the site to make.
    /// </summary>
    public bool IncludeFirstParty { get; init; }
}

/// <summary>
/// Checks that scripts and stylesheets loaded from other sites carry a Subresource Integrity hash, so a compromised CDN
/// cannot change them unnoticed. Pure; <see cref="SecurityMonitor.SubresourceIntegrityAsync"/> reads the DOM.
/// </summary>
public static class SubresourceIntegrityAudit
{
    private static readonly Regex HashToken = new(@"^sha(256|384|512)-[A-Za-z0-9+/]+={0,2}([?][\x21-\x7E]*)?$", RegexOptions.CultureInvariant);

    /// <summary>Checks the elements of a page whose site is <paramref name="siteHost"/>.</summary>
    public static SubresourceIntegrityReport Evaluate(IEnumerable<SubresourceElement> elements, string siteHost, bool includeFirstParty = false)
    {
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentException.ThrowIfNullOrEmpty(siteHost);

        var list = elements.ToList();
        var violations = new List<SubresourceIntegrityViolation>();
        foreach (var element in list)
        {
            var firstParty = ResourceBudgetAudit.IsFirstParty(element.Url, siteHost);
            if (firstParty && !includeFirstParty)
            {
                continue;
            }

            var hasIntegrity = !string.IsNullOrWhiteSpace(element.Integrity);
            if (!hasIntegrity)
            {
                violations.Add(new SubresourceIntegrityViolation(
                    SubresourceIntegrityRule.MissingIntegrity,
                    element.Element,
                    element.Url,
                    "loaded without an integrity hash, so a changed file runs unnoticed."));
                continue;
            }

            if (!HasValidHash(element.Integrity!))
            {
                violations.Add(new SubresourceIntegrityViolation(
                    SubresourceIntegrityRule.MalformedIntegrity,
                    element.Element,
                    element.Url,
                    $"integrity \"{element.Integrity}\" has no sha256-, sha384- or sha512- hash in base64."));
            }

            if (!firstParty && element.CrossOrigin is null)
            {
                violations.Add(new SubresourceIntegrityViolation(
                    SubresourceIntegrityRule.IntegrityWithoutCrossorigin,
                    element.Element,
                    element.Url,
                    "has integrity but no crossorigin attribute, so the browser blocks this cross-origin resource."));
            }
        }

        return new SubresourceIntegrityReport(violations, list.Count);
    }

    internal static bool HasValidHash(string integrity) =>
        integrity.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(token => HashToken.IsMatch(token));
}
