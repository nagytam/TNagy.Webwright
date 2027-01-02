using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace TNagy.Webwright;

/// <summary>Where a certificate stands in its validity period.</summary>
public enum CertificateExpiryStatus
{
    /// <summary>Valid for longer than the warning period.</summary>
    Valid,

    /// <summary>Still valid, but it expires within the warning period.</summary>
    ExpiringSoon,

    /// <summary>Past its expiry date.</summary>
    Expired,

    /// <summary>Not valid yet.</summary>
    NotYetValid,
}

/// <summary>The validity period of a server's certificate.</summary>
public sealed record CertificateExpiryReport(
    string Host,
    string Subject,
    string Issuer,
    DateTimeOffset NotBefore,
    DateTimeOffset NotAfter,
    int DaysRemaining,
    CertificateExpiryStatus Status)
{
    /// <summary>True only when the certificate is valid and not close to expiry.</summary>
    public bool Passed => Status == CertificateExpiryStatus.Valid;

    public override string ToString() => Status switch
    {
        CertificateExpiryStatus.Valid => $"{Host}: certificate expires {NotAfter:yyyy-MM-dd} ({DaysRemaining} days).",
        CertificateExpiryStatus.ExpiringSoon => $"{Host}: certificate expires {NotAfter:yyyy-MM-dd}, in {DaysRemaining} days.",
        CertificateExpiryStatus.Expired => $"{Host}: certificate expired on {NotAfter:yyyy-MM-dd}.",
        _ => $"{Host}: certificate is not valid until {NotBefore:yyyy-MM-dd}.",
    };
}

/// <summary>
/// Reads the certificate a server presents and reports when it expires. It connects directly over TLS, so it needs no
/// browser and no navigation. It checks the dates only: the certificate chain and host name are not validated, so a
/// certificate that is expired or not yet valid is still read and reported.
/// </summary>
public static class TlsExpiry
{
    /// <summary>
    /// Reports the expiry of the certificate served at <paramref name="url"/> (an https URL, port 443 unless the URL says
    /// otherwise). <paramref name="warnDays"/> is the period before expiry that counts as "expiring soon".
    /// </summary>
    public static async Task<CertificateExpiryReport> CheckAsync(string url, int warnDays = 30, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https")
        {
            throw new ArgumentException("The expiry check needs an https URL.", nameof(url));
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));

        using var client = new TcpClient();
        await client.ConnectAsync(uri.Host, uri.Port, timeout.Token).ConfigureAwait(false);
        using var stream = new SslStream(client.GetStream(), leaveInnerStreamOpen: false, userCertificateValidationCallback: (_, _, _, _) => true);
        await stream.AuthenticateAsClientAsync(
            new SslClientAuthenticationOptions { TargetHost = uri.Host },
            timeout.Token).ConfigureAwait(false);

        using var certificate = new X509Certificate2(stream.RemoteCertificate
            ?? throw new WebwrightException($"{uri.Host} did not present a certificate."));
        return Evaluate(uri.Host, certificate.Subject, certificate.Issuer, new DateTimeOffset(certificate.NotBefore.ToUniversalTime()), new DateTimeOffset(certificate.NotAfter.ToUniversalTime()), DateTimeOffset.UtcNow, warnDays);
    }

    /// <summary>Classifies a certificate's validity period at <paramref name="now"/>. Pure; no network needed.</summary>
    public static CertificateExpiryReport Evaluate(
        string host,
        string subject,
        string issuer,
        DateTimeOffset notBefore,
        DateTimeOffset notAfter,
        DateTimeOffset now,
        int warnDays = 30)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(warnDays);
        var remaining = notAfter - now;
        var days = (int)Math.Floor(remaining.TotalDays);
        var status = now < notBefore ? CertificateExpiryStatus.NotYetValid
            : now > notAfter ? CertificateExpiryStatus.Expired
            : days <= warnDays ? CertificateExpiryStatus.ExpiringSoon
            : CertificateExpiryStatus.Valid;
        return new CertificateExpiryReport(host, subject, issuer, notBefore, notAfter, days, status);
    }
}
