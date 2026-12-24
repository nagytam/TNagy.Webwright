namespace TNagy.Webwright.Internal;

/// <summary>Waits for a locator to match one element and returns the protocol's references to it.</summary>
internal static class SingleElement
{
    /// <summary>The object id of the element. The caller owns it and releases it when done.</summary>
    public static async Task<string> ObjectIdAsync(Locator locator, CancellationToken cancellationToken)
    {
        var element = await locator.ElementHandleAsync(null, cancellationToken).ConfigureAwait(false);
        if (element.Scope.Session != locator.Page.Session)
        {
            await element.DisposeAsync().ConfigureAwait(false);
            throw new NotSupportedException("This is not supported for elements in cross-site iframes.");
        }

        return element.ObjectId;
    }

    /// <summary>The DOM domain node id, which the CSS and DOMDebugger domains address elements by.</summary>
    public static async Task<int> NodeIdAsync(Locator locator, CancellationToken cancellationToken)
    {
        var objectId = await ObjectIdAsync(locator, cancellationToken).ConfigureAwait(false);
        try
        {
            return await NodeIdAsync(locator.Page, objectId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await Script.ReleaseAsync(locator.Page.Session, objectId).ConfigureAwait(false);
        }
    }

    public static async Task<int> NodeIdAsync(Page page, string objectId, CancellationToken cancellationToken)
    {
        var session = page.Session;
        await session.SendAsync("DOM.enable", null, cancellationToken).ConfigureAwait(false);

        // Node ids can only be requested once the frontend has the document. DOM.getDocument is only called when
        // needed because it discards earlier node ids, and with them forced pseudo states.
        var nodeId = 0;
        try
        {
            nodeId = await RequestAsync().ConfigureAwait(false);
        }
        catch (CdpException)
        {
            // The document has not been requested yet.
        }

        if (nodeId == 0)
        {
            await session.SendAsync("DOM.getDocument", new { depth = 0 }, cancellationToken).ConfigureAwait(false);
            nodeId = await RequestAsync().ConfigureAwait(false);
        }

        return nodeId;

        async Task<int> RequestAsync()
        {
            var node = await session.SendAsync("DOM.requestNode", new { objectId }, cancellationToken).ConfigureAwait(false);
            return node.GetProperty("nodeId").GetInt32();
        }
    }
}
