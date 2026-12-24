using System.Diagnostics;

namespace TNagy.Webwright.Internal;

/// <summary>One probe result: either done with a value, or still pending with a description of the current state.</summary>
internal readonly record struct Attempt<T>(bool IsDone, T? Value, string State)
{
    public static Attempt<T> Done(T value) => new(true, value, string.Empty);

    public static Attempt<T> Pending(string state) => new(false, default, state);
}

/// <summary>Polling and timeout helpers shared by auto-waiting actions and assertions.</summary>
internal static class Waiter
{
    /// <summary>The longest pause between two attempts.</summary>
    internal static TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>The first pause; it doubles up to <see cref="PollInterval"/>, so that short waits end quickly.</summary>
    private static readonly TimeSpan FirstPause = TimeSpan.FromMilliseconds(5);

    /// <summary>How far past the timeout an attempt that does not return is given before it is cancelled.</summary>
    private static readonly TimeSpan HungAttemptGrace = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Repeats <paramref name="attempt"/> until it reports done. A timeout of zero or less waits forever,
    /// mirroring Playwright's semantics. The token given to an attempt is cancelled when it outlives the timeout,
    /// for example because the page is busy or blocked by a dialog.
    /// </summary>
    public static async Task<T> PollAsync<T>(
        Func<CancellationToken, Task<Attempt<T>>> attempt,
        double timeoutMs,
        string description,
        CancellationToken cancellationToken = default,
        Func<string, Exception>? onTimeout = null)
    {
        var clock = Stopwatch.StartNew();
        var pause = FirstPause;
        var state = "the page did not respond";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // A timeout too long for a timer, such as double.MaxValue, needs no deadline.
        if (timeoutMs > 0 && timeoutMs + HungAttemptGrace.TotalMilliseconds < int.MaxValue)
        {
            deadline.CancelAfter(TimeSpan.FromMilliseconds(timeoutMs) + HungAttemptGrace);
        }

        Exception TimedOut()
        {
            var message = $"Timeout {timeoutMs:0}ms exceeded while {description}. Last state: {state}";
            return onTimeout?.Invoke(message) ?? new WebwrightTimeoutException(message);
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Attempt<T> result;
            try
            {
                result = await attempt(deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw TimedOut();
            }

            if (result.IsDone)
            {
                return result.Value!;
            }

            state = result.State;
            if (timeoutMs > 0 && clock.Elapsed.TotalMilliseconds >= timeoutMs)
            {
                throw TimedOut();
            }

            var limit = PollInterval;
            await Task.Delay(pause < limit ? pause : limit, cancellationToken).ConfigureAwait(false);
            pause = pause < limit ? pause * 2 : limit;
        }
    }

    /// <summary>Runs <paramref name="operation"/> and converts a timeout into <see cref="WebwrightTimeoutException"/>.</summary>
    public static async Task WithTimeoutAsync(double timeoutMs, string description, Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeoutMs > 0)
        {
            cts.CancelAfter(TimeSpan.FromMilliseconds(timeoutMs));
        }

        try
        {
            await operation(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && cts.IsCancellationRequested)
        {
            throw new WebwrightTimeoutException($"Timeout {timeoutMs:0}ms exceeded while {description}.");
        }
    }
}
