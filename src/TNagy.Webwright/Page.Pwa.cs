using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>A problem Chrome found while reading a web app manifest.</summary>
public sealed record ManifestError(string Message, bool Critical, int Line, int Column);

/// <summary>The web app manifest of a page.</summary>
/// <param name="Url">Where the manifest was loaded from.</param>
/// <param name="Text">The manifest as served.</param>
/// <param name="Errors">What Chrome could not parse or did not accept.</param>
public sealed record WebAppManifest(string Url, string Text, IReadOnlyList<ManifestError> Errors)
{
    /// <summary>The manifest as JSON; members such as "name" or "icons" are read from it.</summary>
    public JsonElement Json()
    {
        using var document = JsonDocument.Parse(Text);
        return document.RootElement.Clone();
    }
}

/// <summary>A reason why Chrome would not offer to install the page as an app.</summary>
/// <param name="Id">Chrome's name for it, such as "no-manifest" or "manifest-missing-suitable-icon".</param>
/// <param name="Arguments">Details, by name.</param>
public sealed record InstallabilityError(string Id, IReadOnlyDictionary<string, string> Arguments);

/// <summary>Progressive web app checks.</summary>
public sealed partial class Page
{
    /// <summary>The manifest the page links to, or null when it has none.</summary>
    public async Task<WebAppManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
    {
        var result = await Session.SendAsync("Page.getAppManifest", null, cancellationToken).ConfigureAwait(false);
        var url = result.GetProperty("url").GetString();
        if (string.IsNullOrEmpty(url))
        {
            return null;
        }

        var errors = result.GetProperty("errors").EnumerateArray().Select(e => new ManifestError(
            e.GetProperty("message").GetString()!,
            e.GetProperty("critical").GetInt32() != 0,
            e.GetProperty("line").GetInt32(),
            e.GetProperty("column").GetInt32())).ToArray();
        return new WebAppManifest(url, result.TryGetProperty("data", out var data) ? data.GetString() ?? string.Empty : string.Empty, errors);
    }

    /// <summary>
    /// What keeps the page from being installable as an app; empty when nothing does. A context of its own counts as
    /// private browsing and always has "in-incognito"; use a persistent context for the full verdict.
    /// </summary>
    public async Task<IReadOnlyList<InstallabilityError>> GetInstallabilityErrorsAsync(CancellationToken cancellationToken = default)
    {
        var result = await Session.SendAsync("Page.getInstallabilityErrors", null, cancellationToken).ConfigureAwait(false);
        return result.GetProperty("installabilityErrors").EnumerateArray().Select(e => new InstallabilityError(
            e.GetProperty("errorId").GetString()!,
            e.GetProperty("errorArguments").EnumerateArray().ToDictionary(
                a => a.GetProperty("name").GetString()!, a => a.GetProperty("value").GetString()!))).ToArray();
    }
}
