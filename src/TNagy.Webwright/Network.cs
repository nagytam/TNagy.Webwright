namespace TNagy.Webwright;

/// <summary>Simulated network conditions. Throughput is in bytes per second; -1 means unlimited.</summary>
public sealed record NetworkConditions(bool Offline, double LatencyMs, double DownloadBytesPerSecond, double UploadBytesPerSecond);

/// <summary>Common network profiles, matching the presets offered by Chrome DevTools.</summary>
public static class NetworkPresets
{
    public static NetworkConditions Unthrottled { get; } = new(false, 0, -1, -1);

    public static NetworkConditions Offline { get; } = new(true, 0, 0, 0);

    /// <summary>400 Kbps down and up, 2000 ms latency.</summary>
    public static NetworkConditions Slow3G { get; } = new(false, 2000, 50_000, 50_000);

    /// <summary>1.6 Mbps down, 750 Kbps up, 562.5 ms latency.</summary>
    public static NetworkConditions Fast3G { get; } = new(false, 562.5, 200_000, 93_750);
}
