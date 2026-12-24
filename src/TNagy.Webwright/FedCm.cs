using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>An account offered by a FedCM dialog.</summary>
public sealed record FedCmAccount(string AccountId, string Email, string Name, string GivenName, string IdpConfigUrl, string LoginState);

/// <summary>An open "sign in with" dialog of the browser.</summary>
public sealed class FedCmDialog
{
    private readonly Page _page;

    internal FedCmDialog(Page page, string id, string type, string title, IReadOnlyList<FedCmAccount> accounts)
    {
        _page = page;
        Id = id;
        Type = type;
        Title = title;
        Accounts = accounts;
    }

    internal string Id { get; }

    /// <summary>"AccountChooser", "AutoReauthn", "ConfirmIdpLogin" or "Error".</summary>
    public string Type { get; }

    public string Title { get; }

    /// <summary>The accounts to choose from; <see cref="SelectAccountAsync"/> takes an index into this list.</summary>
    public IReadOnlyList<FedCmAccount> Accounts { get; }

    /// <summary>Signs in with an account, which resolves the page's <c>navigator.credentials.get</c>.</summary>
    public Task SelectAccountAsync(int index, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Accounts.Count);
        return _page.Session.SendAsync("FedCm.selectAccount", new { dialogId = Id, accountIndex = index }, cancellationToken);
    }

    /// <summary>Clicks a button of the dialog: "ConfirmIdpLoginContinue", "ErrorGotIt" or "ErrorMoreDetails".</summary>
    public Task ClickButtonAsync(string button, CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync("FedCm.clickDialogButton", new { dialogId = Id, dialogButton = button }, cancellationToken);

    /// <summary>Closes the dialog, as a user who declines would; the page's request is rejected.</summary>
    /// <param name="triggerCooldown">Also make Chrome hold back further dialogs for the site, as it does for users.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    public Task DismissAsync(bool triggerCooldown = false, CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync("FedCm.dismissDialog", new { dialogId = Id, triggerCooldown }, cancellationToken);
}

/// <summary>
/// Drives the dialogs of Federated Credential Management (<c>navigator.credentials.get({identity: ...})</c>), which
/// are browser UI and not part of the page. Call <see cref="EnableAsync"/> before the page asks for a credential.
/// </summary>
public sealed class FedCm
{
    private readonly Page _page;
    private readonly object _sync = new();
    private bool _enabled;
    private FedCmDialog? _current;
    private TaskCompletionSource<FedCmDialog>? _waiter;

    internal FedCm(Page page) => _page = page;

    /// <summary>Starts reporting dialogs. Also removes the random delay before a failed request is rejected.</summary>
    public async Task EnableAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_enabled)
            {
                _page.Session.EventReceived += OnEvent;
                _enabled = true;
            }
        }

        await _page.Session.SendAsync("FedCm.enable", new { disableRejectionDelay = true }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns the open dialog, waiting for one to appear if there is none.</summary>
    public async Task<FedCmDialog> WaitForDialogAsync(double? timeout = null, CancellationToken cancellationToken = default)
    {
        await EnableAsync(cancellationToken).ConfigureAwait(false);
        Task<FedCmDialog> next;
        lock (_sync)
        {
            if (_current is not null)
            {
                return _current;
            }

            next = (_waiter ??= new TaskCompletionSource<FedCmDialog>(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }

        FedCmDialog? result = null;
        await Waiter.WithTimeoutAsync(
            timeout ?? _page.DefaultTimeout,
            "waiting for a FedCM dialog",
            async ct => result = await next.WaitAsync(ct).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        return result!;
    }

    /// <summary>Forgets that dialogs were dismissed, so that Chrome shows them again.</summary>
    public async Task ResetCooldownAsync(CancellationToken cancellationToken = default)
    {
        await EnableAsync(cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("FedCm.resetCooldown", null, cancellationToken).ConfigureAwait(false);
    }

    private void OnEvent(string method, JsonElement parameters)
    {
        if (method == "FedCm.dialogShown")
        {
            static string Text(JsonElement element, string name) =>
                element.TryGetProperty(name, out var value) ? value.GetString() ?? string.Empty : string.Empty;

            var accounts = parameters.GetProperty("accounts").EnumerateArray().Select(a => new FedCmAccount(
                Text(a, "accountId"), Text(a, "email"), Text(a, "name"), Text(a, "givenName"), Text(a, "idpConfigUrl"), Text(a, "loginState"))).ToArray();
            var dialog = new FedCmDialog(
                _page, Text(parameters, "dialogId"), Text(parameters, "dialogType"), Text(parameters, "title"), accounts);
            lock (_sync)
            {
                _current = dialog;
                _waiter?.TrySetResult(dialog);
                _waiter = null;
            }
        }
        else if (method == "FedCm.dialogClosed")
        {
            var id = parameters.GetProperty("dialogId").GetString();
            lock (_sync)
            {
                if (_current?.Id == id)
                {
                    _current = null;
                }
            }
        }
    }
}
