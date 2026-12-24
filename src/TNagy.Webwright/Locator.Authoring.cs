namespace TNagy.Webwright;

/// <summary>Suggested locators.</summary>
public sealed partial class Locator
{
    /// <summary>
    /// A locator for the element this one matches, preferring what users see (test id, role and name, label, text)
    /// over the page's structure. Waits for the element; this one must match exactly one.
    /// </summary>
    public async Task<PickedLocator> SuggestAsync(double? timeout = null, CancellationToken cancellationToken = default)
    {
        var element = await ElementHandleAsync(timeout, cancellationToken).ConfigureAwait(false);
        using var owned = Lease(element);
        return await Page.GenerateLocatorAsync(element, cancellationToken).ConfigureAwait(false);
    }
}
