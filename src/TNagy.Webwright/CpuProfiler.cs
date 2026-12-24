using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>Time spent in one function itself, excluding the functions it called.</summary>
public sealed record CpuFunctionTime(string FunctionName, string Url, int LineNumber, double SelfTimeMs);

/// <summary>A recorded CPU profile.</summary>
public sealed class CpuProfile
{
    private readonly string _json;

    internal CpuProfile(JsonElement profile)
    {
        _json = profile.GetRawText();
        DurationMs = (profile.GetProperty("endTime").GetDouble() - profile.GetProperty("startTime").GetDouble()) / 1000;
        Functions = Summarize(profile);
    }

    public double DurationMs { get; }

    /// <summary>Every sampled function, the most expensive first. Includes V8's "(idle)" and "(program)" entries.</summary>
    public IReadOnlyList<CpuFunctionTime> Functions { get; }

    /// <summary>Writes the profile in the .cpuprofile format that Chrome DevTools and VS Code open.</summary>
    public Task SaveAsync(string path, CancellationToken cancellationToken = default) => File.WriteAllTextAsync(path, _json, cancellationToken);

    private static IReadOnlyList<CpuFunctionTime> Summarize(JsonElement profile)
    {
        // Each delta is the time before its sample, so it belongs to the previous sample.
        var selfTime = new Dictionary<int, double>();
        if (profile.TryGetProperty("samples", out var samples) && profile.TryGetProperty("timeDeltas", out var deltas))
        {
            for (var i = 0; i + 1 < samples.GetArrayLength(); i++)
            {
                var id = samples[i].GetInt32();
                selfTime[id] = selfTime.GetValueOrDefault(id) + (Math.Max(0, deltas[i + 1].GetDouble()) / 1000);
            }
        }

        return profile.GetProperty("nodes").EnumerateArray()
            .Select(node =>
            {
                var frame = node.GetProperty("callFrame");
                var name = frame.GetProperty("functionName").GetString();
                return (
                    Key: (Name: string.IsNullOrEmpty(name) ? "(anonymous)" : name, Url: frame.GetProperty("url").GetString() ?? string.Empty, Line: frame.GetProperty("lineNumber").GetInt32()),
                    Time: selfTime.GetValueOrDefault(node.GetProperty("id").GetInt32()));
            })
            .GroupBy(n => n.Key)
            .Select(g => new CpuFunctionTime(g.Key.Name, g.Key.Url, g.Key.Line, g.Sum(n => n.Time)))
            .OrderByDescending(f => f.SelfTimeMs)
            .ToArray();
    }
}

/// <summary>Samples the page's JavaScript call stack to show where CPU time goes.</summary>
public sealed class CpuProfiler
{
    private readonly Page _page;
    private bool _recording;

    internal CpuProfiler(Page page) => _page = page;

    /// <summary>Starts profiling, sampling every <paramref name="samplingIntervalMicroseconds"/> microseconds.</summary>
    public async Task StartAsync(int samplingIntervalMicroseconds = 1000, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(samplingIntervalMicroseconds, 1);
        if (_recording)
        {
            throw new WebwrightException("CPU profiling is already in progress.");
        }

        await _page.Session.SendAsync("Profiler.enable", null, cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("Profiler.setSamplingInterval", new { interval = samplingIntervalMicroseconds }, cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("Profiler.start", null, cancellationToken).ConfigureAwait(false);
        _recording = true;
    }

    public async Task<CpuProfile> StopAsync(CancellationToken cancellationToken = default)
    {
        if (!_recording)
        {
            throw new WebwrightException("CPU profiling has not been started.");
        }

        var result = await _page.Session.SendAsync("Profiler.stop", null, cancellationToken).ConfigureAwait(false);
        _recording = false;
        return new CpuProfile(result.GetProperty("profile"));
    }
}
