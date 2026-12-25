using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

public sealed partial class Frame
{
    /// <summary>
    /// Navigates this frame to <paramref name="url"/> and waits for the lifecycle state in <paramref name="options"/>.
    /// Returns the frame's document response, or null for a change of URL fragment.
    /// </summary>
    public Task<Response?> GotoAsync(string url, GotoOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        return Page.NavigateFrameAsync(this, url, options, cancellationToken);
    }

    /// <summary>Replaces this frame's document with the given HTML and waits for it to finish loading.</summary>
    public async Task SetContentAsync(string html, GotoOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(html);
        await Session.SendAsync("Page.setDocumentContent", new { frameId = Id, html }, cancellationToken).ConfigureAwait(false);
        await WaitForLoadStateAsync(options?.Timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits for this frame to navigate, then for its document to load. Unlike the page's version, a frame always waits
    /// for the document to be complete, whichever <paramref name="waitUntil"/> is asked for.
    /// </summary>
    public Task WaitForNavigationAsync(WaitUntilState waitUntil = WaitUntilState.Load, double? timeout = null, CancellationToken cancellationToken = default) =>
        Page.NavigationWaiter(null, waitUntil, timeout, cancellationToken, target: this);

    /// <summary>Runs <paramref name="action"/> and waits for this frame to navigate because of it. See <see cref="WaitForNavigationAsync"/>.</summary>
    public Task RunAndWaitForNavigationAsync(Func<Task> action, WaitUntilState waitUntil = WaitUntilState.Load, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return Page.NavigationWaiter(action, waitUntil, timeout, cancellationToken, target: this);
    }

    /// <summary>The iframe element that shows this frame, in the parent frame. Throws for the main frame.</summary>
    public async Task<ElementHandle?> FrameElementAsync(CancellationToken cancellationToken = default)
    {
        if (ParentFrame is not { } parent)
        {
            throw new WebwrightException("The main frame has no frame element.");
        }

        var owner = await parent.Session.SendAsync("DOM.getFrameOwner", new { frameId = Id }, cancellationToken).ConfigureAwait(false);
        var backendNodeId = owner.GetProperty("backendNodeId").GetInt32();
        var resolved = await parent.Session.SendAsync("DOM.resolveNode", new { backendNodeId }, cancellationToken).ConfigureAwait(false);
        return resolved.TryGetProperty("object", out var remote) && remote.TryGetProperty("objectId", out var objectId)
            ? new ElementHandle(parent, objectId.GetString()!)
            : null;
    }
}
