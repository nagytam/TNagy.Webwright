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

    public event Action<WebSocketFrame>? FrameSent;

    public event Action<WebSocketFrame>? FrameReceived;

    public event Action<WebSocket>? Closed;

    public event Action<string>? SocketError;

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

    internal void Add(WebSocketFrame frame)
    {
        lock (_sync)
        {
            _frames.Add(frame);
            EventWaiter.Raise(FrameAdded, frame);
        }

        _queue.Post(() => EventWaiter.Raise(frame.Sent ? FrameSent : FrameReceived, frame));
    }

    internal void Fail(string error) => _queue.Post(() => EventWaiter.Raise(SocketError, error));

    internal void Close()
    {
        IsClosed = true;
        _queue.Post(() => EventWaiter.Raise(Closed, this));
    }
}
