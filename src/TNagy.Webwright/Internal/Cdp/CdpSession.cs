using System.Text.Json;

namespace TNagy.Webwright.Internal.Cdp;

/// <summary>
/// A protocol session: either the browser itself (<see cref="SessionId"/> is null) or an attached target.
/// Events are filtered to this session.
/// </summary>
internal sealed class CdpSession : IDisposable
{
    private readonly CdpConnection _connection;
    private readonly CancellationTokenSource _aborted = new();
    private volatile Func<string, Exception>? _abortError;

    public CdpSession(CdpConnection connection, string? sessionId)
    {
        _connection = connection;
        SessionId = sessionId;
        _connection.Subscribe(sessionId, OnEvent);
    }

    public string? SessionId { get; }

    public CdpConnection Connection => _connection;

    public bool IsOpen => _connection.IsOpen;

    /// <summary>Raised for events of this session: method name and parameters.</summary>
    public event Action<string, JsonElement>? EventReceived;

    public async Task<JsonElement> SendAsync(string method, object? parameters = null, CancellationToken cancellationToken = default)
    {
        if (_abortError is { } error)
        {
            throw error(method);
        }

        var response = _connection.SendAsync(method, parameters, SessionId, cancellationToken);
        try
        {
            return await response.WaitAsync(_aborted.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && _abortError is not null)
        {
            _ = response.ContinueWith(static t => t.Exception, TaskScheduler.Default);
            throw _abortError(method);
        }
    }

    /// <summary>
    /// Fails pending and later commands of this session, for targets that can no longer answer (crashed or detached).
    /// </summary>
    public void Abort(Func<string, Exception> error)
    {
        _abortError = error;
        _aborted.Cancel();
    }

    private void OnEvent(CdpEvent evt)
    {
        foreach (var handler in Delegate.EnumerateInvocationList(EventReceived))
        {
            try
            {
                handler(evt.Method, evt.Params);
            }
            catch (Exception)
            {
                // One faulty subscriber must not keep the event from the others.
            }
        }
    }

    public void Dispose() => _connection.Unsubscribe(SessionId, OnEvent);
}
