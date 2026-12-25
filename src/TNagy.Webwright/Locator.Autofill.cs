using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>A payment card to autofill. Use test card numbers.</summary>
public sealed record AutofillCard(string Number, string Name, string ExpiryMonth, string ExpiryYear, string Cvc);

/// <summary>A postal address to autofill; members left null stay empty.</summary>
public sealed record AutofillAddress
{
    /// <summary>Name, as one field.</summary>
    public string? FullName { get; init; }

    /// <summary>Organization.</summary>
    public string? Company { get; init; }

    /// <summary>Street address.</summary>
    public string? Street { get; init; }

    /// <summary>City.</summary>
    public string? City { get; init; }

    /// <summary>State, province or region.</summary>
    public string? State { get; init; }

    /// <summary>Postal code.</summary>
    public string? Zip { get; init; }

    /// <summary>Two-letter country code, such as "US".</summary>
    public string? Country { get; init; }

    /// <summary>Telephone number.</summary>
    public string? Phone { get; init; }

    /// <summary>Email address.</summary>
    public string? Email { get; init; }
}

/// <summary>Browser autofill.</summary>
public sealed partial class Locator
{
    /// <summary>
    /// Fills the card form that the matched field belongs to the way the browser's autofill does, which is not the
    /// same as typing: it follows the fields' <c>autocomplete</c> hints and fires autofill's events.
    /// </summary>
    public Task AutofillAsync(AutofillCard card, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        var data = new
        {
            number = card.Number,
            name = card.Name,
            expiryMonth = card.ExpiryMonth,
            expiryYear = card.ExpiryYear,
            cvc = card.Cvc,
        };
        return TriggerAutofillAsync(fieldId => new { fieldId, card = data }, timeout, cancellationToken);
    }

    /// <summary>Fills the address form that the matched field belongs to the way the browser's autofill does.</summary>
    public Task AutofillAsync(AutofillAddress address, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        var fields = new (string Name, string? Value)[]
            {
                ("NAME_FULL", address.FullName),
                ("COMPANY_NAME", address.Company),
                ("ADDRESS_HOME_STREET_ADDRESS", address.Street),
                ("ADDRESS_HOME_CITY", address.City),
                ("ADDRESS_HOME_STATE", address.State),
                ("ADDRESS_HOME_ZIP", address.Zip),
                ("ADDRESS_HOME_COUNTRY", address.Country),
                ("PHONE_HOME_WHOLE_NUMBER", address.Phone),
                ("EMAIL_ADDRESS", address.Email),
            }
            .Where(f => f.Value is not null)
            .Select(f => new { name = f.Name, value = f.Value })
            .ToArray();
        return TriggerAutofillAsync(fieldId => new { fieldId, address = new { fields } }, timeout, cancellationToken);
    }

    private Task TriggerAutofillAsync(Func<int, object> parameters, double? timeout, CancellationToken cancellationToken) =>
        PerformAsync("autofill", timeout, null, async (el, ct) =>
        {
            var node = await el.Session.SendAsync("DOM.describeNode", new { objectId = el.ObjectId }, ct).ConfigureAwait(false);
            var fieldId = node.GetProperty("node").GetProperty("backendNodeId").GetInt32();
            await el.Session.SendAsync("Autofill.trigger", parameters(fieldId), ct).ConfigureAwait(false);

            // Filling happens after the command has answered.
            var filled = await el.Scope.CallFunctionAsync(
                el.ObjectId, "function() { return !!this.value; }", [], returnByValue: true, ct).ConfigureAwait(false);
            return filled.GetProperty("value").GetBoolean()
                ? Attempt<bool>.Done(true)
                : Attempt<bool>.Pending("the browser has not filled the field; it may not recognize it");
        }, cancellationToken);
}
