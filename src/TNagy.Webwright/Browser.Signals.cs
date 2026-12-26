using System.Runtime.InteropServices;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Where a launched browser keeps its artifacts. Set from the launch options; empty for a connected browser.</summary>
internal sealed record LaunchPaths(string? ArtifactsDir, string? DownloadsPath, string? TracesDir)
{
    // A relative trace path goes into the traces directory, or the artifacts directory when that is not set.
    public string ResolveTrace(string path) =>
        !Path.IsPathRooted(path) && (TracesDir ?? ArtifactsDir) is { } directory ? Path.Combine(directory, path) : path;
}

public sealed partial class Browser
{
    private readonly List<IDisposable> _signalRegistrations = new();

    /// <summary>The artifact directories the browser was launched with.</summary>
    internal LaunchPaths Paths { get; init; } = new(null, null, null);

    // Closes the browser when the host process is asked to stop. The browser is killed here; the signal's default
    // action then ends the process, as it would without the library.
    internal void RegisterSignals(bool sigint, bool sigterm, bool sighup)
    {
        if (_process is null)
        {
            return;
        }

        var process = _process;
        void Close(PosixSignalContext context) => process.KillNow();
        if (sigint)
        {
            Register(PosixSignal.SIGINT, Close);
        }

        if (sigterm)
        {
            Register(PosixSignal.SIGTERM, Close);
        }

        if (sighup && !RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Register(PosixSignal.SIGHUP, Close);
        }
    }

    private void Register(PosixSignal signal, Action<PosixSignalContext> handler)
    {
        try
        {
            _signalRegistrations.Add(PosixSignalRegistration.Create(signal, context => handler(context)));
        }
        catch (PlatformNotSupportedException)
        {
            // The platform cannot report this signal.
        }
    }

    private void DisposeSignals()
    {
        foreach (var registration in _signalRegistrations)
        {
            registration.Dispose();
        }

        _signalRegistrations.Clear();
    }
}
