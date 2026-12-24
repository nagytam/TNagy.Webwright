namespace TNagy.Webwright.Internal;

/// <summary>Runs callbacks one at a time, in the order they were posted, away from the protocol receive loop.</summary>
internal sealed class EventQueue
{
    private readonly object _sync = new();
    private Task _tail = Task.CompletedTask;

    public void Post(Action callback)
    {
        lock (_sync)
        {
            _tail = _tail.ContinueWith(
                _ =>
                {
                    try
                    {
                        callback();
                    }
                    catch (Exception)
                    {
                        // A faulty subscriber must not stop later events.
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
        }
    }

    /// <summary>Completes when everything posted so far has run.</summary>
    public Task DrainAsync()
    {
        lock (_sync)
        {
            return _tail;
        }
    }
}
