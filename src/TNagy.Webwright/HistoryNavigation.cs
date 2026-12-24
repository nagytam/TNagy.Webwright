namespace TNagy.Webwright;

/// <summary>The outcome of <see cref="Page.GoBackAsync"/> or <see cref="Page.GoForwardAsync"/>. Converts to <see cref="Navigated"/>.</summary>
/// <param name="Navigated">False when there was no history entry to go to.</param>
/// <param name="Response">
/// The response of the new document. Null when nothing was requested, such as for a page restored from the
/// back-forward cache.
/// </param>
public readonly record struct HistoryNavigation(bool Navigated, Response? Response)
{
    public static implicit operator bool(HistoryNavigation navigation) => navigation.Navigated;
}
