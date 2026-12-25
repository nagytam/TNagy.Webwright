using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>A JavaScript alert, confirm, prompt or beforeunload dialog.</summary>
public sealed class Dialog
{
    private readonly CdpSession _session;
    private int _handled;

    internal Dialog(CdpSession session, Page page, string type, string message, string? defaultValue)
    {
        _session = session;
        Page = page;
        Type = type;
        Message = message;
        DefaultValue = defaultValue;
    }

    /// <summary>The page the dialog opened in.</summary>
    public Page Page { get; }

    /// <summary>"alert", "confirm", "prompt" or "beforeunload".</summary>
    public string Type { get; }

    public string Message { get; }

    /// <summary>The default value of a prompt dialog.</summary>
    public string? DefaultValue { get; }

    public bool IsHandled => Volatile.Read(ref _handled) == 1;

    /// <summary>Accepts the dialog. For prompts, <paramref name="promptText"/> is the entered value.</summary>
    public Task AcceptAsync(string? promptText = null, CancellationToken cancellationToken = default) =>
        HandleAsync(accept: true, promptText, cancellationToken);

    /// <summary>Dismisses the dialog (cancel / false).</summary>
    public Task DismissAsync(CancellationToken cancellationToken = default) =>
        HandleAsync(accept: false, null, cancellationToken);

    private async Task HandleAsync(bool accept, string? promptText, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _handled, 1) == 1)
        {
            throw new WebwrightException("The dialog has already been handled.");
        }

        await _session.SendAsync(
            "Page.handleJavaScriptDialog",
            new { accept, promptText },
            cancellationToken).ConfigureAwait(false);
    }
}
