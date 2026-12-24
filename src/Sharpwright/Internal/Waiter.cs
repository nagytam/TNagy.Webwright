using System.Diagnostics;

namespace Sharpwright.Internal;

/// <summary>One probe result: either done with a value, or still pending with a description of the current state.</summary>
internal readonly record struct Attempt<T>(bool IsDone, T? Value, string State)
{
    public static Attempt<T> Done(T value) => new(true, value, string.Empty);

    public static Attempt<T> Pending(string state) => new(false, default, state);
}

/// <summary>Polling and timeout helpers shared by auto-waiting actions and assertions.</summary>
internal static class Waiter
{
    internal static TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Repeats <paramref name="attempt"/> until it reports done. A timeout of zero or less waits forever,
    /// mirroring Playwright's semantics.
    /// </summary>
    public static async Task<T> PollAsync<T>(
        Func<CancellationToken, Task<Attempt<T>>> attempt,
        double timeoutMs,
        string description,
        CancellationToken cancellationToken = default,
        Func<string, Exception>? onTimeout = null)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await attempt(cancellationToken).ConfigureAwait(false);
            if (result.IsDone)
            {
                return result.Value!;
            }

            if (timeoutMs > 0 && clock.Elapsed.TotalMilliseconds >= timeoutMs)
            {
                var message = $"Timeout {timeoutMs:0}ms exceeded while {description}. Last state: {result.State}";
                throw onTimeout?.Invoke(message) ?? new SharpwrightTimeoutException(message);
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Runs <paramref name="operation"/> and converts a timeout into <see cref="SharpwrightTimeoutException"/>.</summary>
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
            throw new SharpwrightTimeoutException($"Timeout {timeoutMs:0}ms exceeded while {description}.");
        }
    }
}
