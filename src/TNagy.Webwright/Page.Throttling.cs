namespace TNagy.Webwright;

/// <summary>CPU slowdown factors for <see cref="Page.ThrottleAsync"/>. A factor of 4 makes the CPU four times slower.</summary>
public static class CpuThrottling
{
    /// <summary>No slowdown.</summary>
    public const double None = 1;

    /// <summary>The mobile slowdown that Lighthouse applies by default.</summary>
    public const double MobileDefault = 4;
}

public sealed partial class Page
{
    /// <summary>
    /// Applies network conditions and a CPU slowdown until the returned scope is disposed, then restores the settings
    /// the page had before. Pass null for <paramref name="network"/> to leave the network alone, and
    /// <see cref="CpuThrottling.None"/> to leave the CPU alone.
    /// </summary>
    /// <example>
    /// <code>
    /// await using (await page.ThrottleAsync(NetworkPresets.Slow3G, CpuThrottling.MobileDefault))
    /// {
    ///     await page.GotoAsync(url);
    ///     ...
    /// }
    /// </code>
    /// </example>
    public async Task<IAsyncDisposable> ThrottleAsync(
        NetworkConditions? network = null,
        double cpuRate = CpuThrottling.None,
        CancellationToken cancellationToken = default)
    {
        if (cpuRate < CpuThrottling.None)
        {
            throw new ArgumentOutOfRangeException(nameof(cpuRate), "The throttling rate must be at least 1.");
        }

        NetworkConditions? previousNetwork;
        double? previousCpu;
        lock (_emulation)
        {
            previousNetwork = _networkConditions;
            previousCpu = _cpuRate;
        }

        var scope = new ThrottleScope(this, network is not null, previousNetwork, cpuRate != CpuThrottling.None, previousCpu);
        try
        {
            if (network is not null)
            {
                await EmulateNetworkConditionsAsync(network, cancellationToken).ConfigureAwait(false);
            }

            if (cpuRate != CpuThrottling.None)
            {
                await SetCpuThrottlingRateAsync(cpuRate, cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return scope;
    }

    private sealed class ThrottleScope(
        Page page,
        bool restoreNetwork,
        NetworkConditions? previousNetwork,
        bool restoreCpu,
        double? previousCpu) : IAsyncDisposable
    {
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            if (restoreNetwork)
            {
                lock (page._emulation)
                {
                    page._networkConditions = previousNetwork;
                }

                await page.ApplyNetworkConditionsAsync(CancellationToken.None).ConfigureAwait(false);
            }

            if (restoreCpu)
            {
                await page.SetCpuThrottlingRateAsync(previousCpu ?? CpuThrottling.None, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}
