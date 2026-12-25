using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TNagy.Webwright.Tests.Infrastructure;

/// <summary>
/// Waits for a condition to hold, polling it, instead of sleeping for a guessed time. Fails the test when the
/// condition does not hold within the timeout.
/// </summary>
public static class Eventually
{
    private const int PollMs = 20;

    public static async Task UntilAsync(Func<bool> condition, string description, int timeoutMs = 10_000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > timeoutMs)
            {
                Assert.Fail($"Timed out after {timeoutMs} ms waiting for {description}.");
            }

            await Task.Delay(PollMs).ConfigureAwait(false);
        }
    }

    public static async Task UntilAsync(Func<Task<bool>> condition, string description, int timeoutMs = 10_000)
    {
        var watch = Stopwatch.StartNew();
        while (!await condition().ConfigureAwait(false))
        {
            if (watch.ElapsedMilliseconds > timeoutMs)
            {
                Assert.Fail($"Timed out after {timeoutMs} ms waiting for {description}.");
            }

            await Task.Delay(PollMs).ConfigureAwait(false);
        }
    }
}
