using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Coverage of one JavaScript resource.</summary>
public sealed record JsCoverageEntry(string Url, int TotalBytes, int UsedBytes)
{
    public int UnusedBytes => TotalBytes - UsedBytes;
}

/// <summary>Rule usage of one stylesheet.</summary>
public sealed record CssCoverageEntry(string StyleSheetUrl, int TotalRules, int UsedRules)
{
    public int UnusedRules => TotalRules - UsedRules;
}

/// <summary>The result of <see cref="Coverage.StopAsync"/>.</summary>
public sealed record CoverageReport(IReadOnlyList<JsCoverageEntry> Js, IReadOnlyList<CssCoverageEntry> Css);

/// <summary>
/// Collects which JavaScript bytes and CSS rules executed or matched, to report unused code.
/// JavaScript uses V8 precise coverage in block mode; CSS uses rule usage tracking.
/// Inline scripts (no URL) and TNagy.Webwright's own engine are excluded from the JavaScript report.
/// </summary>
public sealed class Coverage
{
    private readonly Page _page;
    private readonly Dictionary<string, string> _styleSheetUrls = new();
    private bool _js;
    private bool _css;

    internal Coverage(Page page)
    {
        _page = page;
        page.Session.EventReceived += OnEvent;
    }

    public async Task StartAsync(bool javaScript = true, bool css = true, CancellationToken cancellationToken = default)
    {
        if (javaScript)
        {
            await _page.Session.SendAsync("Profiler.enable", null, cancellationToken).ConfigureAwait(false);
            await _page.Session.SendAsync(
                "Profiler.startPreciseCoverage",
                new { callCount = false, detailed = true },
                cancellationToken).ConfigureAwait(false);
            _js = true;
        }

        if (css)
        {
            await _page.Session.SendAsync("DOM.enable", null, cancellationToken).ConfigureAwait(false);
            // CSS.enable reports every existing stylesheet through styleSheetAdded, so URLs are known before rules are tracked.
            await _page.Session.SendAsync("CSS.enable", null, cancellationToken).ConfigureAwait(false);
            await _page.Session.SendAsync("CSS.startRuleUsageTracking", null, cancellationToken).ConfigureAwait(false);
            _css = true;
        }
    }

    public async Task<CoverageReport> StopAsync(CancellationToken cancellationToken = default)
    {
        var js = new List<JsCoverageEntry>();
        if (_js)
        {
            var result = await _page.Session.SendAsync("Profiler.takePreciseCoverage", null, cancellationToken).ConfigureAwait(false);
            await _page.Session.SendAsync("Profiler.stopPreciseCoverage", null, cancellationToken).ConfigureAwait(false);
            js.AddRange(JsCoverageMath.FromProfile(result.GetProperty("result")));
            _js = false;
        }

        var css = new List<CssCoverageEntry>();
        if (_css)
        {
            var result = await _page.Session.SendAsync("CSS.stopRuleUsageTracking", null, cancellationToken).ConfigureAwait(false);
            css.AddRange(CssCoverageMath.FromRuleUsage(result.GetProperty("ruleUsage"), _styleSheetUrls));
            _css = false;
        }

        return new CoverageReport(js, css);
    }

    private void OnEvent(string method, JsonElement parameters)
    {
        if (method == "CSS.styleSheetAdded")
        {
            var header = parameters.GetProperty("header");
            _styleSheetUrls[header.GetProperty("styleSheetId").GetString() ?? string.Empty] = header.GetProperty("sourceURL").GetString() ?? string.Empty;
        }
    }
}

/// <summary>Pure computation of JavaScript coverage from a V8 profile. Exposed for unit tests.</summary>
internal static class JsCoverageMath
{
    public static IEnumerable<JsCoverageEntry> FromProfile(JsonElement scripts)
    {
        foreach (var script in scripts.EnumerateArray())
        {
            var url = script.GetProperty("url").GetString() ?? string.Empty;
            if (url.Length == 0 || url == PageScript.SourceUrl)
            {
                continue;
            }

            var ranges = new List<(int Start, int End, int Count)>();
            foreach (var function in script.GetProperty("functions").EnumerateArray())
            {
                foreach (var range in function.GetProperty("ranges").EnumerateArray())
                {
                    ranges.Add((range.GetProperty("startOffset").GetInt32(), range.GetProperty("endOffset").GetInt32(), range.GetProperty("count").GetInt32()));
                }
            }

            if (ranges.Count > 0)
            {
                yield return Compute(url, ranges);
            }
        }
    }

    /// <summary>
    /// Ranges are applied in order: a function's outer range comes first and nested ranges override it, as V8 reports them.
    /// Total size is the largest offset seen, which equals the script length for the top-level range.
    /// </summary>
    public static JsCoverageEntry Compute(string url, IReadOnlyList<(int Start, int End, int Count)> ranges)
    {
        var total = ranges.Max(r => r.End);
        var used = new bool[total];
        foreach (var (start, end, count) in ranges)
        {
            for (var i = start; i < end && i < total; i++)
            {
                used[i] = count > 0;
            }
        }

        return new JsCoverageEntry(url, total, used.Count(b => b));
    }
}

/// <summary>Pure computation of CSS rule usage. Exposed for unit tests.</summary>
internal static class CssCoverageMath
{
    public static IEnumerable<CssCoverageEntry> FromRuleUsage(JsonElement ruleUsage, IReadOnlyDictionary<string, string> urls)
    {
        var groups = new Dictionary<string, (int Total, int Used)>();
        foreach (var rule in ruleUsage.EnumerateArray())
        {
            var id = rule.GetProperty("styleSheetId").GetString() ?? string.Empty;
            var used = rule.GetProperty("used").GetBoolean();
            groups.TryGetValue(id, out var current);
            groups[id] = (current.Total + 1, current.Used + (used ? 1 : 0));
        }

        foreach (var (id, counts) in groups)
        {
            urls.TryGetValue(id, out var url);
            yield return new CssCoverageEntry(url ?? string.Empty, counts.Total, counts.Used);
        }
    }
}
