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
}
