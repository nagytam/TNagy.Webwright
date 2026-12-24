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

    private readonly ICdpTransport _transport;
    private readonly ConcurrentDictionary<int, PendingCommand> _pending = new();
    private readonly CancellationTokenSource _lifetime = new();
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
        var payload = JsonSerializer.Serialize(envelope, Internal.Json.Options);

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
                var text = await _transport.ReceiveAsync(_lifetime.Token).ConfigureAwait(false);
                if (text is null)
                {
                    break;
                }

                Dispatch(text);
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

    internal void Dispatch(string text)
    {
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;

        if (root.TryGetProperty("id", out var idElement))
        {
            if (!_pending.TryRemove(idElement.GetInt32(), out var pending))
            {
                return;
            }

            if (root.TryGetProperty("error", out var error))
            {
                var message = error.TryGetProperty("message", out var m) ? m.GetString() : null;
                pending.Completion.TrySetException(new CdpException(pending.Method, message ?? "unknown error"));
            }
            else
            {
                var result = root.TryGetProperty("result", out var r) ? r.Clone() : EmptyObject;
                pending.Completion.TrySetResult(result);
            }

            return;
        }

        if (root.TryGetProperty("method", out var methodElement))
        {
            var method = methodElement.GetString() ?? string.Empty;
            var sessionId = root.TryGetProperty("sessionId", out var s) ? s.GetString() : null;
            var parameters = root.TryGetProperty("params", out var p) ? p.Clone() : EmptyObject;
            var evt = new CdpEvent(sessionId, method, parameters);
            RunWithoutInlining(() =>
            {
                foreach (var handler in EventReceived?.GetInvocationList() ?? Array.Empty<Delegate>())
                {
                    try
                    {
                        ((Action<CdpEvent>)handler)(evt);
                    }
                    catch (Exception)
                    {
                        // A faulty subscriber must neither stop the receive loop nor starve the other subscribers.
                    }
                }
            });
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

        try
        {
            RunWithoutInlining(() => Closed?.Invoke());
        }
        catch (Exception)
        {
            // Ignore subscriber failures during shutdown.
        }
    }

    /// <summary>
    /// Raises events so that code awaiting something an event handler completes does not resume on this thread.
    /// If it did, and then blocked (as test runners may), no further replies would be read. The runtime does not
    /// resume awaiting code inline on a thread that has a synchronization context of its own.
    /// </summary>
    private static void RunWithoutInlining(Action raise)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new EventSynchronizationContext());
        try
        {
            raise();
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
