using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

// Events of every page of the context, forwarded from the pages, as Playwright has them.
public sealed partial class BrowserContext
{
    /// <summary>
    /// Raised when a dialog opens in any page of the context. Dialogs nobody handles are dismissed; with a handler here
    /// the dialog is left to the handler.
    /// </summary>
    public event EventHandler<Dialog>? Dialog;

    /// <summary>Raised when a page of the context closes.</summary>
    public event EventHandler<Page>? PageClose;

    /// <summary>Raised when a page of the context fires its load event.</summary>
    public event EventHandler<Page>? PageLoad;

    /// <summary>Raised for an uncaught error in any page of the context.</summary>
    public event EventHandler<WebError>? WebError;

    /// <summary>Raised when a frame is attached to any page of the context.</summary>
    public event EventHandler<Frame>? FrameAttached;

    /// <summary>Raised when a frame is detached from any page of the context.</summary>
    public event EventHandler<Frame>? FrameDetached;

    /// <summary>Raised when a frame of any page of the context navigates.</summary>
    public event EventHandler<Frame>? FrameNavigated;

    internal bool HasDialogListener => Dialog is not null;

    internal void RaiseDialog(Page page, Dialog dialog) => EventWaiter.RaiseEvent(Dialog, this, dialog);

    internal void RaisePageLoad(Page page) => EventWaiter.RaiseEvent(PageLoad, this, page);

    internal void RaisePageClose(Page page) => EventWaiter.RaiseEvent(PageClose, this, page);

    internal void RaiseWebError(Page page, string error) => EventWaiter.RaiseEvent(WebError, this, new WebError(page, error));

    internal void RaiseFrameAttached(Frame frame) => EventWaiter.RaiseEvent(FrameAttached, this, frame);

    internal void RaiseFrameDetached(Frame frame) => EventWaiter.RaiseEvent(FrameDetached, this, frame);

    internal void RaiseFrameNavigated(Frame frame) => EventWaiter.RaiseEvent(FrameNavigated, this, frame);

    /// <summary>Raised when a dialog that was open in a page of the context closes.</summary>
    public event EventHandler<Dialog>? DialogClosed;

    internal void RaiseDialogClosed(Dialog dialog) => EventWaiter.RaiseEvent(DialogClosed, this, dialog);

    /// <summary>Waits for a console message from any page of the context. The page is in <see cref="ConsoleMessage.Page"/>.</summary>
    public Task<ConsoleMessage> WaitForConsoleMessageAsync(Func<ConsoleMessage, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        ConsoleWaiter(predicate, null, timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and waits for a console message it causes in any page of the context.</summary>
    public Task<ConsoleMessage> RunAndWaitForConsoleMessageAsync(Func<Task> action, Func<ConsoleMessage, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return ConsoleWaiter(predicate, action, timeout, cancellationToken);
    }

    private Task<ConsoleMessage> ConsoleWaiter(Func<ConsoleMessage, bool>? predicate, Func<Task>? action, double? timeout, CancellationToken cancellationToken)
    {
        var (subscribe, unsubscribe) = EventWaiter.Adapt<ConsoleMessage>(h => Console += h, h => Console -= h);
        return Matching(subscribe, unsubscribe, predicate ?? (_ => true), action, timeout ?? DefaultTimeout, "waiting for a console message", cancellationToken);
    }
}
