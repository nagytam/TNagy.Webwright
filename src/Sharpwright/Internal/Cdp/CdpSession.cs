using System.Text.Json;

namespace Sharpwright.Internal.Cdp;

/// <summary>
/// A protocol session: either the browser itself (<see cref="SessionId"/> is null) or an attached target.
/// Events are filtered to this session.
/// </summary>
internal sealed class CdpSession : IDisposable
{
    private readonly CdpConnection _connection;

    public CdpSession(CdpConnection connection, string? sessionId)
    {
        _connection = connection;
        SessionId = sessionId;
        _connection.EventReceived += OnEvent;
    }

    public string? SessionId { get; }

    public CdpConnection Connection => _connection;

    public bool IsOpen => _connection.IsOpen;

    /// <summary>Raised for events of this session: method name and parameters.</summary>
    public event Action<string, JsonElement>? EventReceived;

    public Task<JsonElement> SendAsync(string method, object? parameters = null, CancellationToken cancellationToken = default) =>
        _connection.SendAsync(method, parameters, SessionId, cancellationToken);

    private void OnEvent(CdpEvent evt)
    {
        if (evt.SessionId == SessionId)
        {
            EventReceived?.Invoke(evt.Method, evt.Params);
        }
    }

    public void Dispose() => _connection.EventReceived -= OnEvent;
}
