using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>One installed version of a service worker script.</summary>
public sealed record ServiceWorkerVersion(string Id, string ScriptUrl, string Status, string RunningStatus);

/// <summary>A service worker registration with its versions (the installing, waiting and active one).</summary>
public sealed record ServiceWorkerRegistration(string Id, string ScopeUrl, IReadOnlyList<ServiceWorkerVersion> Versions);

/// <summary>
/// Inspects and controls service worker registrations through the CDP ServiceWorker domain.
/// State is kept from the domain's events, so call <see cref="EnableAsync"/> before reading it.
/// </summary>
public sealed class ServiceWorkers
{
    private readonly Page _page;
    private readonly object _lock = new();
    private readonly Dictionary<string, (string ScopeUrl, bool IsDeleted)> _registrations = new();
    private readonly Dictionary<string, (string RegistrationId, string ScriptUrl, string Status, string RunningStatus)> _versions = new();
    private bool _enabled;

    internal ServiceWorkers(Page page)
    {
        _page = page;
    }

    /// <summary>Starts tracking registrations. Chrome reports the current ones right after this.</summary>
    public async Task EnableAsync(CancellationToken cancellationToken = default)
    {
        if (_enabled)
        {
            return;
        }

        _page.Session.EventReceived += OnEvent;
        await _page.Session.SendAsync("ServiceWorker.enable", null, cancellationToken).ConfigureAwait(false);
        _enabled = true;
    }

    /// <summary>Stops tracking registrations and clears what was collected.</summary>
    public async Task DisableAsync(CancellationToken cancellationToken = default)
    {
        if (!_enabled)
        {
            return;
        }

        await _page.Session.SendAsync("ServiceWorker.disable", null, cancellationToken).ConfigureAwait(false);
        _page.Session.EventReceived -= OnEvent;
        lock (_lock)
        {
            _registrations.Clear();
            _versions.Clear();
        }

        _enabled = false;
    }

    /// <summary>Current registrations that have not been removed, with their versions.</summary>
    public async Task<IReadOnlyList<ServiceWorkerRegistration>> RegistrationsAsync(CancellationToken cancellationToken = default)
    {
        await EnableAsync(cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            return _registrations
                .Where(r => !r.Value.IsDeleted)
                .Select(r => new ServiceWorkerRegistration(
                    r.Key,
                    r.Value.ScopeUrl,
                    _versions
                        .Where(v => v.Value.RegistrationId == r.Key)
                        .Select(v => new ServiceWorkerVersion(v.Key, v.Value.ScriptUrl, v.Value.Status, v.Value.RunningStatus))
                        .ToArray()))
                .ToArray();
        }
    }

    /// <summary>Unregisters the worker whose scope is <paramref name="scopeUrl"/>.</summary>
    public async Task UnregisterAsync(string scopeUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(scopeUrl);
        await EnableAsync(cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("ServiceWorker.unregister", new { scopeURL = scopeUrl }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Forces an update check of the registration for <paramref name="scopeUrl"/>.</summary>
    public async Task UpdateAsync(string scopeUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(scopeUrl);
        await EnableAsync(cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("ServiceWorker.updateRegistration", new { scopeURL = scopeUrl }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts the worker of the registration for <paramref name="scopeUrl"/>.</summary>
    public async Task StartAsync(string scopeUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(scopeUrl);
        await EnableAsync(cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("ServiceWorker.startWorker", new { scopeURL = scopeUrl }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stops a running worker version by its id.</summary>
    public async Task StopAsync(string versionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(versionId);
        await EnableAsync(cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("ServiceWorker.stopWorker", new { versionId }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Delivers a push message to the worker of <paramref name="scopeUrl"/>, as a push service would. The worker
    /// receives a "push" event; no subscription is needed.
    /// </summary>
    public async Task DeliverPushMessageAsync(string scopeUrl, string data, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        var registrationId = await RegistrationIdAsync(scopeUrl, cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync(
            "ServiceWorker.deliverPushMessage", new { origin = OriginOf(scopeUrl), registrationId, data }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Fires a background "sync" event with <paramref name="tag"/> in the worker of <paramref name="scopeUrl"/>.</summary>
    /// <param name="scopeUrl">The registration's scope.</param>
    /// <param name="tag">The tag of the event.</param>
    /// <param name="lastChance">The event's lastChance flag: the browser will not retry if the handler fails.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    public async Task DispatchSyncEventAsync(string scopeUrl, string tag, bool lastChance = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        var registrationId = await RegistrationIdAsync(scopeUrl, cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync(
            "ServiceWorker.dispatchSyncEvent",
            new { origin = OriginOf(scopeUrl), registrationId, tag, lastChance },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Fires a "periodicsync" event with <paramref name="tag"/> in the worker of <paramref name="scopeUrl"/>.</summary>
    public async Task DispatchPeriodicSyncEventAsync(string scopeUrl, string tag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        var registrationId = await RegistrationIdAsync(scopeUrl, cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync(
            "ServiceWorker.dispatchPeriodicSyncEvent", new { origin = OriginOf(scopeUrl), registrationId, tag }, cancellationToken).ConfigureAwait(false);
    }

    private static string OriginOf(string scopeUrl) => new Uri(scopeUrl).GetLeftPart(UriPartial.Authority);

    private async Task<string> RegistrationIdAsync(string scopeUrl, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(scopeUrl);
        await EnableAsync(cancellationToken).ConfigureAwait(false);

        // Registrations are reported by events that may still be on their way.
        return await Waiter.PollAsync(
            _ =>
            {
                lock (_lock)
                {
                    var found = _registrations.FirstOrDefault(r => !r.Value.IsDeleted && r.Value.ScopeUrl == scopeUrl).Key;
                    return Task.FromResult(found is not null
                        ? Attempt<string>.Done(found)
                        : Attempt<string>.Pending("no registration has this scope"));
                }
            },
            _page.DefaultTimeout,
            $"looking for the service worker registration of \"{scopeUrl}\"",
            cancellationToken).ConfigureAwait(false);
    }

    private void OnEvent(string method, JsonElement parameters)
    {
        switch (method)
        {
            case "ServiceWorker.workerRegistrationUpdated":
                lock (_lock)
                {
                    foreach (var r in parameters.GetProperty("registrations").EnumerateArray())
                    {
                        _registrations[r.GetProperty("registrationId").GetString()!] = (
                            r.GetProperty("scopeURL").GetString() ?? string.Empty,
                            r.GetProperty("isDeleted").GetBoolean());
                    }
                }

                break;

            case "ServiceWorker.workerVersionUpdated":
                lock (_lock)
                {
                    foreach (var v in parameters.GetProperty("versions").EnumerateArray())
                    {
                        _versions[v.GetProperty("versionId").GetString()!] = (
                            v.GetProperty("registrationId").GetString()!,
                            v.GetProperty("scriptURL").GetString() ?? string.Empty,
                            v.GetProperty("status").GetString() ?? string.Empty,
                            v.GetProperty("runningStatus").GetString() ?? string.Empty);
                    }
                }

                break;
        }
    }
}
