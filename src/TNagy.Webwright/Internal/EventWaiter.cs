namespace TNagy.Webwright.Internal;

/// <summary>Waits for the next occurrence of an event, optionally running the action that causes it.</summary>
internal static class EventWaiter
{
    /// <summary>The subscription is made before this method first yields, so events raised by the action are not missed.</summary>
    public static async Task<T> WaitAsync<T>(
        Action<Action<T>> subscribe,
        Action<Action<T>> unsubscribe,
        Func<Task>? action,
        double timeoutMs,
        string description,
        CancellationToken cancellationToken)
    {
        var raised = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(T value) => raised.TrySetResult(value);
        subscribe(Handler);
        try
        {
            await Waiter.WithTimeoutAsync(timeoutMs, description, async ct =>
            {
                if (action is not null)
                {
                    await action().WaitAsync(ct).ConfigureAwait(false);
                }

                await raised.Task.WaitAsync(ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
            return await raised.Task.ConfigureAwait(false);
        }
        finally
        {
            unsubscribe(Handler);
        }
    }

    /// <summary>Runs every handler; one that throws does not affect the others or the caller.</summary>
    public static void Raise<T>(Action<T>? handlers, T value)
    {
        foreach (var handler in handlers?.GetInvocationList() ?? Array.Empty<Delegate>())
        {
            try
            {
                ((Action<T>)handler)(value);
            }
            catch (Exception)
            {
                // A faulty subscriber must not break target setup.
            }
        }
    }

    /// <summary>Like <see cref="Raise{T}(Action{T}?, T)"/>, for events whose handlers take the sender as well.</summary>
    public static void RaiseEvent<T>(EventHandler<T>? handlers, object sender, T value)
    {
        foreach (var handler in handlers?.GetInvocationList() ?? Array.Empty<Delegate>())
        {
            try
            {
                ((EventHandler<T>)handler)(sender, value);
            }
            catch (Exception)
            {
                // A faulty subscriber must not break target setup.
            }
        }
    }

    /// <summary>
    /// Bridges an event with <c>(sender, value)</c> handlers to the <see cref="Action{T}"/> form the waiters use.
    /// The bridge for each handler is remembered, so unsubscribing removes the same delegate that was added.
    /// </summary>
    public static (Action<Action<T>> Subscribe, Action<Action<T>> Unsubscribe) Adapt<T>(
        Action<EventHandler<T>> add, Action<EventHandler<T>> remove)
    {
        var bridges = new System.Collections.Concurrent.ConcurrentDictionary<Action<T>, EventHandler<T>>();
        return (
            h =>
            {
                EventHandler<T> bridge = (_, value) => h(value);
                bridges[h] = bridge;
                add(bridge);
            },
            h =>
            {
                if (bridges.TryRemove(h, out var bridge))
                {
                    remove(bridge);
                }
            });
    }

    /// <summary>Waits for the next occurrence of an event with <c>(sender, value)</c> handlers.</summary>
    public static Task<T> WaitEventAsync<T>(
        Action<EventHandler<T>> add,
        Action<EventHandler<T>> remove,
        Func<Task>? action,
        double timeoutMs,
        string description,
        CancellationToken cancellationToken)
    {
        var (subscribe, unsubscribe) = Adapt(add, remove);
        return WaitAsync(subscribe, unsubscribe, action, timeoutMs, description, cancellationToken);
    }
}
