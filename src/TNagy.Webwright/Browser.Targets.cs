using System.Text.Json;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>
/// Attaches to every page and service worker the browser creates, paused until it has been set up,
/// and hands them to their context.
/// </summary>
public sealed partial class Browser
{
    private Task StartAutoAttachAsync(CancellationToken cancellationToken)
    {
        Connection.EventReceived += OnBrowserEvent;
        return Connection.SendAsync(
            "Target.setAutoAttach",
            new
            {
                autoAttach = true,
                waitForDebuggerOnStart = true,
                flatten = true,
                filter = new[] { new { type = "page" }, new { type = "service_worker" } },
            },
            null,
            cancellationToken);
    }

    private void OnBrowserEvent(CdpEvent evt)
    {
        if (evt.SessionId is not null)
        {
            return;
        }

        if (evt.Method.StartsWith("Browser.download", StringComparison.Ordinal))
        {
            OnDownloadEvent(evt);
        }
        else if (evt.Method == "Target.attachedToTarget")
        {
            var sessionId = evt.Params.GetProperty("sessionId").GetString()!;
            var info = evt.Params.GetProperty("targetInfo");
            var type = info.GetProperty("type").GetString();
            var contextId = info.TryGetProperty("browserContextId", out var c) ? c.GetString() : null;
            var targetId = info.GetProperty("targetId").GetString()!;
            if (type == "browser")
            {
                // A CDPSession's own; it must stay attached.
                return;
            }

            if (type == "page")
            {
                // A tab being created may be one of the library's own; wait until that is known.
                var creating = _creatingHidden;
                if (creating is { IsCompleted: false })
                {
                    _ = creating.ContinueWith(_ => OnBrowserEvent(evt), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                    return;
                }

                lock (_hidden)
                {
                    if (_hidden.TryGetValue(targetId, out var hidden))
                    {
                        hidden.TrySetResult(new CdpSession(Connection, sessionId));
                        return;
                    }
                }
            }

            var context = Contexts.FirstOrDefault(x => (x.Id ?? _defaultContextId) == contextId);
            var session = new CdpSession(Connection, sessionId);
            if (context is not null && type == "page")
            {
                context.OnPageAttached(
                    session,
                    targetId,
                    info.TryGetProperty("openerId", out var opener) ? opener.GetString() : null,
                    !evt.Params.TryGetProperty("waitingForDebugger", out var waiting) || waiting.GetBoolean());
            }
            else if (context is not null && type == "service_worker"
                && info.GetProperty("url").GetString() is { } url
                && !url.StartsWith("chrome-extension://", StringComparison.Ordinal))
            {
                // The browser's own component extensions have workers too; those are not the site's.
                context.OnServiceWorkerAttached(session, url);
            }
            else
            {
                // Targets of the default context, such as the tab the browser starts with.
                _ = ReleaseAsync(session);
            }
        }
        else if (evt.Method == "Target.detachedFromTarget")
        {
            var sessionId = evt.Params.GetProperty("sessionId").GetString()!;
            foreach (var context in Contexts)
            {
                context.OnTargetDetached(sessionId);
            }
        }
    }

    // Touched by the receive loop only.
    private readonly Dictionary<string, Download> _downloads = new();

    private void OnDownloadEvent(CdpEvent evt)
    {
        var guid = evt.Params.GetProperty("guid").GetString()!;
        if (evt.Method == "Browser.downloadWillBegin")
        {
            var frameId = evt.Params.GetProperty("frameId").GetString()!;
            var url = evt.Params.GetProperty("url").GetString()!;
            var name = evt.Params.GetProperty("suggestedFilename").GetString()!;
            foreach (var context in Contexts)
            {
                if (context.StartDownload(frameId, guid, url, name) is { } download)
                {
                    _downloads[guid] = download;
                    break;
                }
            }
        }
        else if (evt.Method == "Browser.downloadProgress" && evt.Params.GetProperty("state").GetString() is { } state && state != "inProgress"
            && _downloads.Remove(guid, out var finished))
        {
            finished.Complete(state == "completed" ? null : state);
        }
    }

    // ----- The library's own tabs -----

    private readonly SemaphoreSlim _hiddenGate = new(1, 1);
    private readonly Dictionary<string, TaskCompletionSource<CdpSession>> _hidden = new();
    private volatile Task? _creatingHidden;

    /// <summary>Opens a tab that does not count as a page of the context. It is paused until resumed.</summary>
    internal async Task<(string TargetId, CdpSession Session)> CreateHiddenPageAsync(string? browserContextId, CancellationToken cancellationToken)
    {
        await _hiddenGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var known = new TaskCompletionSource();
        string targetId;
        var attached = new TaskCompletionSource<CdpSession>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _creatingHidden = known.Task;
            var created = await Connection.SendAsync(
                "Target.createTarget", new { url = "about:blank", browserContextId, background = true }, null, cancellationToken).ConfigureAwait(false);
            targetId = created.GetProperty("targetId").GetString()!;
            lock (_hidden)
            {
                _hidden[targetId] = attached;
            }
        }
        finally
        {
            known.SetResult();
            _hiddenGate.Release();
        }

        return (targetId, await attached.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false));
    }

    internal async Task CloseHiddenPageAsync(string targetId, CdpSession session)
    {
        try
        {
            await Connection.SendAsync("Target.closeTarget", new { targetId }, null).ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // Already gone.
        }

        lock (_hidden)
        {
            _hidden.Remove(targetId);
        }

        session.Dispose();
    }

    internal async Task ReleaseAsync(CdpSession session)
    {
        try
        {
            await session.SendAsync("Runtime.runIfWaitingForDebugger").ConfigureAwait(false);
            await Connection.SendAsync("Target.detachFromTarget", new { sessionId = session.SessionId }, null).ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The target is already gone.
        }
        finally
        {
            session.Dispose();
        }
    }
}
