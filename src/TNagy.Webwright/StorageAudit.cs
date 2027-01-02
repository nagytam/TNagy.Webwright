using System.Text;
using System.Text.RegularExpressions;

namespace TNagy.Webwright;

/// <summary>A rule checked by <see cref="StorageContentAudit"/>.</summary>
public enum StorageRule
{
    /// <summary>A key name suggests a password or secret (for example <c>password</c>, <c>api_key</c>).</summary>
    SensitiveKeyName,

    /// <summary>A value contains an email address.</summary>
    EmailAddress,

    /// <summary>A value contains a payment card number that passes the Luhn check.</summary>
    PaymentCardNumber,

    /// <summary>A value contains a JSON Web Token, which grants access to whoever holds it.</summary>
    JsonWebToken,

    /// <summary>A value is larger than <see cref="StorageAuditOptions.MaxValueBytes"/>.</summary>
    LargeValue,
}

/// <summary>One entry of the page's web storage.</summary>
/// <param name="Area">"local" for localStorage, "session" for sessionStorage.</param>
/// <param name="Key">The key.</param>
/// <param name="Value">The value. It is searched for personal data and never copied into a report.</param>
public sealed record StorageAreaItem(string Area, string Key, string Value);

/// <summary>One problem found in the page's web storage. The value is never included in the report.</summary>
public sealed record StorageViolation(StorageRule Rule, string Area, string Key, string Message);

/// <summary>The result of <see cref="StorageContentAudit.Evaluate"/> or <see cref="SecurityMonitor.StorageAsync"/>.</summary>
public sealed record StorageAuditReport(IReadOnlyList<StorageViolation> Violations, int EntriesChecked, long TotalBytes)
{
    public bool Passed => Violations.Count == 0;

    public override string ToString() => Passed
        ? $"No storage problems in {EntriesChecked} entr{(EntriesChecked == 1 ? "y" : "ies")} ({TotalBytes} bytes)."
        : string.Join(Environment.NewLine, Violations.Select(v => $"{v.Rule}: {v.Area}/{v.Key}: {v.Message}"));
}

/// <summary>Which storage rules apply, and what counts as too large.</summary>
public sealed class StorageAuditOptions
{
    /// <summary>The largest value allowed, in UTF-8 bytes. The default is 100 KB.</summary>
    public int MaxValueBytes { get; init; } = 100 * 1024;

    /// <summary>Look for email addresses, payment card numbers and JSON Web Tokens in values. On by default.</summary>
    public bool CheckValueContent { get; init; } = true;

    /// <summary>Key names to leave out. An entry ending in <c>*</c> matches any name with that prefix.</summary>
    public IReadOnlyCollection<string> IgnoreKeys { get; init; } = [];
}

/// <summary>
/// Checks what a page keeps in localStorage and sessionStorage: sensitive key names, personal data, tokens and oversized
/// values. Pure; <see cref="SecurityMonitor.StorageAsync"/> reads the storage of the page.
/// </summary>
public static class StorageContentAudit
{
    private static readonly Regex SensitiveKey = new(
        @"password|passwd|secret|api[-_]?key|private[-_]?key", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex Email = new(
        @"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}", RegexOptions.CultureInvariant);

    private static readonly Regex CardCandidate = new(@"(?<!\d)\d(?:[ -]?\d){12,18}(?!\d)", RegexOptions.CultureInvariant);

    private static readonly Regex Jwt = new(
        @"eyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}", RegexOptions.CultureInvariant);

    /// <summary>Checks the entries. Values are only searched, never copied into the report.</summary>
    public static StorageAuditReport Evaluate(IEnumerable<StorageAreaItem> entries, StorageAuditOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        options ??= new StorageAuditOptions();

        var list = entries.ToList();
        var violations = new List<StorageViolation>();
        long totalBytes = 0;
        foreach (var entry in list)
        {
            if (IsIgnored(entry.Key, options.IgnoreKeys))
            {
                continue;
            }

            var bytes = Encoding.UTF8.GetByteCount(entry.Value ?? string.Empty);
            totalBytes += bytes;
            void Add(StorageRule rule, string message) => violations.Add(new StorageViolation(rule, entry.Area, entry.Key, message));

            if (SensitiveKey.IsMatch(entry.Key))
            {
                Add(StorageRule.SensitiveKeyName, "the key name suggests a password or secret is stored here.");
            }

            if (bytes > options.MaxValueBytes)
            {
                Add(StorageRule.LargeValue, $"{bytes} bytes; the limit is {options.MaxValueBytes}.");
            }

            if (options.CheckValueContent)
            {
                var value = entry.Value ?? string.Empty;
                if (Email.IsMatch(value))
                {
                    Add(StorageRule.EmailAddress, "the value contains an email address.");
                }

                if (CardCandidate.Matches(value).Any(m => PassesLuhn(m.Value)))
                {
                    Add(StorageRule.PaymentCardNumber, "the value contains a number that passes the card check.");
                }

                if (Jwt.IsMatch(value))
                {
                    Add(StorageRule.JsonWebToken, "the value contains a JSON Web Token.");
                }
            }
        }

        return new StorageAuditReport(violations, list.Count, totalBytes);
    }

    /// <summary>The Luhn check used for payment card numbers. Spaces and dashes are ignored.</summary>
    internal static bool PassesLuhn(string candidate)
    {
        var digits = candidate.Where(char.IsAsciiDigit).Select(c => c - '0').ToArray();
        if (digits.Length < 13 || digits.Length > 19)
        {
            return false;
        }

        var sum = 0;
        var doubleIt = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var d = digits[i];
            if (doubleIt)
            {
                d *= 2;
                if (d > 9)
                {
                    d -= 9;
                }
            }

            sum += d;
            doubleIt = !doubleIt;
        }

        return sum % 10 == 0;
    }

    internal static bool IsIgnored(string key, IEnumerable<string> patterns) =>
        patterns.Any(p => p.EndsWith('*')
            ? key.StartsWith(p[..^1], StringComparison.Ordinal)
            : string.Equals(key, p, StringComparison.Ordinal));
}
