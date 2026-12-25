using System.Collections.Concurrent;
using System.Text.Json;

namespace TNagy.Webwright.Internal.Cdp;

/// <summary>A protocol event pushed by the browser. <see cref="SessionId"/> is null for browser-level events.</summary>
internal readonly record struct CdpEvent(string? SessionId, string Method, JsonElement Params);

/// <summary>
/// Multiplexes Chrome DevTools Protocol commands and events over one transport.
/// Commands are correlated by id; events are raised on the receive loop, so handlers must not await protocol calls directly.
/// </summary>
internal sealed class CdpConnection : IAsyncDisposable
{
    private static readonly JsonElement EmptyObject = ParseEmptyObject();
    private static readonly EventSynchronizationContext EventContext = new();

    private readonly ICdpTransport _transport;
    private readonly ConcurrentDictionary<int, PendingCommand> _pending = new();
    private readonly CancellationTokenSource _lifetime = new();
    // Handlers by session id ("" for the browser itself), so that an event costs the same however many targets there are.
    private readonly ConcurrentDictionary<string, Action<CdpEvent>> _sessionHandlers = new();
    private readonly Task _receiveLoop;
    private int _nextId;
    private int _closed; // 0 = open, 1 = closed

    public CdpConnection(ICdpTransport transport)
    {
        _transport = transport;
        _receiveLoop = Task.Run(ReceiveLoopAsync);
    }

    /// <summary>Raised for every event received from the browser.</summary>
    public event Action<CdpEvent>? EventReceived;

    /// <summary>Raised once when the connection is lost or disposed.</summary>
    public event Action? Closed;

    public bool IsOpen => Volatile.Read(ref _closed) == 0;

    /// <summary>Calls <paramref name="handler"/> for the events of one session, null being the browser itself.</summary>
    public void Subscribe(string? sessionId, Action<CdpEvent> handler) =>
        _sessionHandlers.AddOrUpdate(sessionId ?? string.Empty, handler, (_, existing) => existing + handler);

    public void Unsubscribe(string? sessionId, Action<CdpEvent> handler)
    {
        var key = sessionId ?? string.Empty;
        while (_sessionHandlers.TryGetValue(key, out var existing))
        {
            var remaining = existing - handler;
            if (remaining is null
                    ? _sessionHandlers.TryRemove(new KeyValuePair<string, Action<CdpEvent>>(key, existing))
                    : _sessionHandlers.TryUpdate(key, remaining, existing))
            {
                return;
            }
        }
    }

    public async Task<JsonElement> SendAsync(string method, object? parameters, string? sessionId, CancellationToken cancellationToken = default)
    {
        if (!IsOpen)
        {
            throw new TargetClosedException($"Cannot send \"{method}\": the browser connection is closed.");
        }

        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = new PendingCommand(method, tcs);

        // The connection may have closed between the check above and registering the command.
        if (!IsOpen)
        {
            _pending.TryRemove(id, out _);
            throw new TargetClosedException($"Cannot send \"{method}\": the browser connection is closed.");
        }

        using var registration = cancellationToken.Register(() =>
        {
            if (_pending.TryRemove(id, out _))
            {
                tcs.TrySetCanceled(cancellationToken);
            }
        });

        var envelope = new Dictionary<string, object?>
        {
            ["id"] = id,
            ["method"] = method,
        };
        if (parameters is not null)
        {
            envelope["params"] = parameters;
        }

        if (sessionId is not null)
        {
            envelope["sessionId"] = sessionId;
        }
        var payload = JsonSerializer.SerializeToUtf8Bytes(envelope, Internal.Json.Options);

        try
        {
            await _transport.SendAsync(payload, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _pending.TryRemove(id, out _);
            throw new TargetClosedException($"Failed to send \"{method}\": {ex.Message}");
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    private async Task ReceiveLoopAsync()
    {
        string reason = "the browser connection was closed";
        try
        {
            while (!_lifetime.IsCancellationRequested)
            {
                if (await _transport.ReceiveAsync(_lifetime.Token).ConfigureAwait(false) is not { } message)
                {
                    break;
                }

                Dispatch(message.Span);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_lifetime.IsCancellationRequested)
        {
            reason = $"the browser connection failed: {ex.Message}";
        }
        catch (OperationCanceledException)
        {
            reason = "the connection was disposed";
        }
        finally
        {
            Fail(reason);
        }
    }

    internal void Dispatch(ReadOnlySpan<byte> message)
    {
        // One self-contained copy of the message; results and event parameters are views into it.
        var reader = new Utf8JsonReader(message);
        var root = JsonElement.ParseValue(ref reader);

        if (root.TryGetProperty("id", out var idElement))
        {
            if (!_pending.TryRemove(idElement.GetInt32(), out var pending))
            {
                return;
            }

            if (root.TryGetProperty("error", out var error))
            {
                var text = error.TryGetProperty("message", out var m) ? m.GetString() : null;
                pending.Completion.TrySetException(new CdpException(pending.Method, text ?? "unknown error"));
            }
            else
            {
                pending.Completion.TrySetResult(root.TryGetProperty("result", out var r) ? r : EmptyObject);
            }

            return;
        }

        if (root.TryGetProperty("method", out var methodElement))
        {
            var method = methodElement.GetString() ?? string.Empty;
            var sessionId = root.TryGetProperty("sessionId", out var s) ? s.GetString() : null;
            var parameters = root.TryGetProperty("params", out var p) ? p : EmptyObject;
            Raise(new CdpEvent(sessionId, method, parameters));
        }
    }

    private void Raise(CdpEvent evt)
    {
        // Code that awaits something a handler completes must not resume on this thread: if it did, and then blocked
        // (as test runners may), no further replies would be read. The runtime does not resume awaiting code inline on
        // a thread that has a synchronization context of its own.
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(EventContext);
        try
        {
            Invoke(EventReceived, evt);
            if (_sessionHandlers.TryGetValue(evt.SessionId ?? string.Empty, out var handlers))
            {
                Invoke(handlers, evt);
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static void Invoke(Action<CdpEvent>? handlers, CdpEvent evt)
    {
        foreach (var handler in Delegate.EnumerateInvocationList(handlers))
        {
            try
            {
                handler(evt);
            }
            catch (Exception)
            {
                // A faulty subscriber must neither stop the receive loop nor starve the other subscribers.
            }
        }
    }

    private void Fail(string reason)
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1)
        {
            return;
        }

        foreach (var id in _pending.Keys.ToArray())
        {
            if (_pending.TryRemove(id, out var pending))
            {
                pending.Completion.TrySetException(new TargetClosedException($"Cannot complete \"{pending.Method}\": {reason}."));
            }
        }

        _sessionHandlers.Clear();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(EventContext);
        try
        {
            Closed?.Invoke();
        }
        catch (Exception)
        {
            // Ignore subscriber failures during shutdown.
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private sealed class EventSynchronizationContext : SynchronizationContext
    {
    }

    public async ValueTask DisposeAsync()
    {
        Fail("the connection was disposed");
        _lifetime.Cancel();
        await _transport.DisposeAsync().ConfigureAwait(false);
        try
        {
            await _receiveLoop.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The loop swallows its own errors; this only guards against cancellation noise.
        }
        _lifetime.Dispose();
    }

    private static JsonElement ParseEmptyObject()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }

    private sealed record PendingCommand(string Method, TaskCompletionSource<JsonElement> Completion);
}
