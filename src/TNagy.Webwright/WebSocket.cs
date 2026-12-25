using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>One WebSocket message. Text messages have <see cref="Text"/>, binary ones <see cref="Binary"/>.</summary>
public sealed record WebSocketFrame(bool Sent, string? Text, byte[]? Binary);

/// <summary>
/// A WebSocket opened by a page or worker, for inspection. See <see cref="Page.WebSocket"/>.
/// </summary>
public sealed class WebSocket
{
    private readonly object _sync = new();
    private readonly List<WebSocketFrame> _frames = new();
    private readonly EventQueue _queue;
    private readonly Func<double> _timeout;
    private event Action<WebSocketFrame>? FrameAdded;

    internal WebSocket(string url, EventQueue queue, Func<double> timeout)
    {
        Url = url;
        _queue = queue;
        _timeout = timeout;
    }

    public string Url { get; }

    public bool IsClosed { get; private set; }

    /// <summary>Every message seen so far, in order.</summary>
    public IReadOnlyList<WebSocketFrame> Frames
    {
        get
        {
            lock (_sync)
            {
                return _frames.ToArray();
            }
        }
    }

    public event EventHandler<WebSocketFrame>? FrameSent;

    public event EventHandler<WebSocketFrame>? FrameReceived;

    public event EventHandler<WebSocket>? Close;

    public event EventHandler<string>? SocketError;

    /// <summary>Returns the first message, past or future, that matches <paramref name="predicate"/>.</summary>
    public async Task<WebSocketFrame> WaitForFrameAsync(Func<WebSocketFrame, bool> predicate, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var found = new TaskCompletionSource<WebSocketFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(WebSocketFrame frame)
        {
            if (predicate(frame))
            {
                found.TrySetResult(frame);
            }
        }

        lock (_sync)
        {
            if (_frames.FirstOrDefault(predicate) is { } earlier)
            {
                return earlier;
            }

            FrameAdded += Check;
        }

        try
        {
            await Waiter.WithTimeoutAsync(
                timeout ?? _timeout(),
                $"waiting for a WebSocket frame of {Url}",
                ct => found.Task.WaitAsync(ct),
                cancellationToken).ConfigureAwait(false);
            return await found.Task.ConfigureAwait(false);
        }
        finally
        {
            lock (_sync)
            {
                FrameAdded -= Check;
            }
        }
    }

    /// <summary>Returns the first message sent by the page that matches <paramref name="predicate"/>, past or future.</summary>
    public Task<WebSocketFrame> WaitForFrameSentAsync(Func<WebSocketFrame, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        WaitForFrameAsync(frame => frame.Sent && (predicate?.Invoke(frame) ?? true), timeout, cancellationToken);

    /// <summary>Returns the first message received by the page that matches <paramref name="predicate"/>, past or future.</summary>
    public Task<WebSocketFrame> WaitForFrameReceivedAsync(Func<WebSocketFrame, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        WaitForFrameAsync(frame => !frame.Sent && (predicate?.Invoke(frame) ?? true), timeout, cancellationToken);

    /// <summary>Runs <paramref name="action"/> and returns the first sent message that matches, which may have arrived before the action ended.</summary>
    public async Task<WebSocketFrame> RunAndWaitForFrameSentAsync(Func<Task> action, Func<WebSocketFrame, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        var waiting = WaitForFrameSentAsync(predicate, timeout, cancellationToken);
        await action().ConfigureAwait(false);
        return await waiting.ConfigureAwait(false);
    }

    /// <summary>Runs <paramref name="action"/> and returns the first received message that matches, which may have arrived before the action ended.</summary>
    public async Task<WebSocketFrame> RunAndWaitForFrameReceivedAsync(Func<Task> action, Func<WebSocketFrame, bool>? predicate = null, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        var waiting = WaitForFrameReceivedAsync(predicate, timeout, cancellationToken);
        await action().ConfigureAwait(false);
        return await waiting.ConfigureAwait(false);
    }

    internal void Add(WebSocketFrame frame)
    {
        lock (_sync)
        {
            _frames.Add(frame);
            EventWaiter.Raise(FrameAdded, frame);
        }

        _queue.Post(() => EventWaiter.RaiseEvent(frame.Sent ? FrameSent : FrameReceived, this, frame));
    }

    internal void Fail(string error) => _queue.Post(() => EventWaiter.RaiseEvent(SocketError, this, error));

    internal void MarkClosed()
    {
        IsClosed = true;
        _queue.Post(() => EventWaiter.RaiseEvent(Close, this, this));
    }
}
