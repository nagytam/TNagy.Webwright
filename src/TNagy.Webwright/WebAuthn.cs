using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Configuration of a virtual FIDO authenticator.</summary>
public sealed class VirtualAuthenticatorOptions
{
    /// <summary>"ctap2" (passkeys, default) or "u2f".</summary>
    public string Protocol { get; set; } = "ctap2";

    /// <summary>"internal" (default), "usb", "nfc" or "ble".</summary>
    public string Transport { get; set; } = "internal";

    /// <summary>Supports discoverable (resident) credentials, which passkeys require.</summary>
    public bool HasResidentKey { get; set; } = true;

    public bool HasUserVerification { get; set; } = true;

    /// <summary>Whether user verification always succeeds.</summary>
    public bool IsUserVerified { get; set; } = true;

    public bool AutomaticPresenceSimulation { get; set; } = true;
}

/// <summary>A credential stored by a virtual authenticator. Binary fields are base64 strings.</summary>
public sealed class VirtualCredential
{
    public required string CredentialId { get; set; }

    public bool IsResidentCredential { get; set; }

    public required string RpId { get; set; }

    /// <summary>PKCS#8 private key, base64 encoded.</summary>
    public required string PrivateKey { get; set; }

    public string? UserHandle { get; set; }

    public int SignCount { get; set; }
}

/// <summary>A virtual FIDO authenticator attached to a page, for testing passkey and security-key flows.</summary>
public sealed class VirtualAuthenticator
{
    private readonly Page _page;

    internal VirtualAuthenticator(Page page, string id)
    {
        _page = page;
        Id = id;
    }

    public string Id { get; }

    public async Task AddCredentialAsync(VirtualCredential credential, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(credential);
        await _page.Session.SendAsync("WebAuthn.addCredential", new { authenticatorId = Id, credential }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<VirtualCredential>> GetCredentialsAsync(CancellationToken cancellationToken = default)
    {
        var response = await _page.Session.SendAsync("WebAuthn.getCredentials", new { authenticatorId = Id }, cancellationToken).ConfigureAwait(false);
        return response.GetProperty("credentials").Deserialize<List<VirtualCredential>>(Json.Options) ?? new List<VirtualCredential>();
    }

    public Task RemoveAsync(CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync("WebAuthn.removeVirtualAuthenticator", new { authenticatorId = Id }, cancellationToken);
}

public static class VirtualAuthenticators
{
    /// <summary>Attaches a virtual authenticator to the page. Used by <see cref="Page.AddVirtualAuthenticatorAsync"/>.</summary>
    internal static async Task<VirtualAuthenticator> AddAsync(Page page, VirtualAuthenticatorOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        await page.Session.SendAsync("WebAuthn.enable", new { enableUI = false }, cancellationToken).ConfigureAwait(false);
        var response = await page.Session.SendAsync(
            "WebAuthn.addVirtualAuthenticator",
            new
            {
                options = new
                {
                    protocol = options.Protocol,
                    transport = options.Transport,
                    hasResidentKey = options.HasResidentKey,
                    hasUserVerification = options.HasUserVerification,
                    isUserVerified = options.IsUserVerified,
                    automaticPresenceSimulation = options.AutomaticPresenceSimulation,
                },
            },
            cancellationToken).ConfigureAwait(false);
        return new VirtualAuthenticator(page, response.GetProperty("authenticatorId").GetString()!);
    }
}
