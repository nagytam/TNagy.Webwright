using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>
/// Page performance measurements. Times are in milliseconds from navigation start; a null value was not observed
/// (for example, <see cref="Inp"/> is null until the user interacts with the page).
/// </summary>
public sealed record WebVitalsReport(
    double? Lcp,
    double Cls,
    double? Inp,
    double? Fcp,
    double? Ttfb,
    int RequestCount,
    long TransferBytes,
    int DomNodes,
    long JsHeapBytes)
{
    /// <summary>CSS-like description of the largest contentful element, such as "img#hero".</summary>
    public string? LcpElement { get; init; }

    /// <summary>Main-thread tasks longer than 50 ms, in the order they ran.</summary>
    public IReadOnlyList<LongTask> LongTasks { get; init; } = [];

    /// <summary>The number of long tasks.</summary>
    public int LongTaskCount => LongTasks.Count;

    /// <summary>
    /// Total blocking time: the part of each long task beyond 50 ms, counting only tasks that start after first
    /// contentful paint (all tasks count when no paint was observed). It approximates the Lighthouse metric, which
    /// ends at time to interactive; this one ends at the last long task seen.
    /// </summary>
    public double TotalBlockingTime =>
        LongTasks.Where(task => Fcp is null || task.StartTime >= Fcp).Sum(task => Math.Max(0, task.Duration - 50));
}

/// <summary>A main-thread task that ran longer than 50 ms. Times are in milliseconds from navigation start.</summary>
public sealed record LongTask(double StartTime, double Duration);

/// <summary>A measurement that was over its budget, or that had a budget but was not observed (<see cref="Actual"/> is null).</summary>
public sealed record BudgetViolation(string Metric, double Limit, double? Actual)
{
    public override string ToString() => Actual is null
        ? $"{Metric} was not measured (budget {Limit})"
        : $"{Metric} is {Actual:0.###}, over the budget of {Limit}";
}

/// <summary>Upper limits for a page's performance. Only the limits that are set are checked.</summary>
public sealed class PerformanceBudget
{
    public double? Lcp { get; init; }

    public double? Cls { get; init; }

    public double? Inp { get; init; }

    public double? Fcp { get; init; }

    public double? Ttfb { get; init; }

    public int? RequestCount { get; init; }

    public long? TransferBytes { get; init; }

    public int? DomNodes { get; init; }

    public long? JsHeapBytes { get; init; }

    /// <summary>The total blocking time, see <see cref="WebVitalsReport.TotalBlockingTime"/>.</summary>
    public double? TotalBlockingTime { get; init; }

    /// <summary>The number of main-thread tasks longer than 50 ms.</summary>
    public int? LongTaskCount { get; init; }

    /// <summary>The thresholds web.dev rates as "good": LCP 2.5 s, CLS 0.1, INP 200 ms.</summary>
    public static PerformanceBudget CoreWebVitals { get; } = new() { Lcp = 2500, Cls = 0.1, Inp = 200 };

    /// <summary>Every limit the report breaks. An empty list means the page is within budget.</summary>
    public IReadOnlyList<BudgetViolation> Check(WebVitalsReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var violations = new List<BudgetViolation>();
        void Compare(string metric, double? limit, double? actual)
        {
            if (limit is { } max && (actual is null || actual > max))
            {
                violations.Add(new BudgetViolation(metric, max, actual));
            }
        }

        Compare(nameof(Lcp), Lcp, report.Lcp);
        Compare(nameof(Cls), Cls, report.Cls);
        Compare(nameof(Inp), Inp, report.Inp);
        Compare(nameof(Fcp), Fcp, report.Fcp);
        Compare(nameof(Ttfb), Ttfb, report.Ttfb);
        Compare(nameof(RequestCount), RequestCount, report.RequestCount);
        Compare(nameof(TransferBytes), TransferBytes, report.TransferBytes);
        Compare(nameof(DomNodes), DomNodes, report.DomNodes);
        Compare(nameof(JsHeapBytes), JsHeapBytes, report.JsHeapBytes);
        Compare(nameof(TotalBlockingTime), TotalBlockingTime, report.TotalBlockingTime);
        Compare(nameof(LongTaskCount), LongTaskCount, report.LongTaskCount);
        return violations;
    }
}

/// <summary>
/// Measures Core Web Vitals with the browser's PerformanceObserver. Call <see cref="StartAsync"/> before navigating or
/// interacting: without it, slow-interaction (INP) data for past events is incomplete.
/// </summary>
public sealed class WebVitals
{
    private const string Observer = """
(() => {
  if (window.__webwrightVitals) return;
  const data = { lcp: null, lcpElement: null, fcp: null, cls: 0, sessionValue: 0, sessionStart: 0, sessionEnd: 0, interactions: new Map(), firstInput: null, longTasks: [] };
  const handlers = {
    'largest-contentful-paint': (e) => {
      data.lcp = e.startTime;
      data.lcpElement = e.element ? e.element.localName + (e.element.id ? '#' + e.element.id : '') : null;
    },
    'paint': (e) => { if (e.name === 'first-contentful-paint') data.fcp = e.startTime; },
    // CLS is the largest burst of shifts: less than 1s apart and no more than 5s long.
    'layout-shift': (e) => {
      if (e.hadRecentInput) return;
      if (data.sessionValue && e.startTime - data.sessionEnd < 1000 && e.startTime - data.sessionStart < 5000) {
        data.sessionValue += e.value;
      } else {
        data.sessionValue = e.value;
        data.sessionStart = e.startTime;
      }
      data.sessionEnd = e.startTime;
      data.cls = Math.max(data.cls, data.sessionValue);
    },
    'event': (e) => {
      if (e.interactionId) data.interactions.set(e.interactionId, Math.max(e.duration, data.interactions.get(e.interactionId) || 0));
    },
    'first-input': (e) => { data.firstInput = e.duration; },
    'longtask': (e) => { data.longTasks.push({ startTime: e.startTime, duration: e.duration }); },
  };
  const observers = [];
  for (const [type, handle] of Object.entries(handlers)) {
    const observer = new PerformanceObserver((list) => list.getEntries().forEach(handle));
    observer.observe({ type, buffered: true, durationThreshold: 16 });
    observers.push([observer, handle]);
  }
  window.__webwrightVitals = () => {
    for (const [observer, handle] of observers) observer.takeRecords().forEach(handle);
    // INP ignores one outlier for every 50 interactions.
    const durations = Array.from(data.interactions.values()).sort((a, b) => b - a);
    const inp = durations.length ? durations[Math.min(durations.length - 1, Math.floor(durations.length / 50))] : data.firstInput;
    const navigation = performance.getEntriesByType('navigation')[0];
    const resources = performance.getEntriesByType('resource');
    return {
      lcp: data.lcp, lcpElement: data.lcpElement, cls: data.cls, inp, fcp: data.fcp,
      ttfb: navigation && navigation.responseStart > 0 ? navigation.responseStart : null,
      requestCount: resources.length + (navigation ? 1 : 0),
      transferBytes: resources.reduce((sum, r) => sum + r.transferSize, navigation ? navigation.transferSize : 0),
      domNodes: document.getElementsByTagName('*').length,
      longTasks: data.longTasks,
    };
  };
})()
""";

    private readonly Page _page;
    private bool _installed;

    internal WebVitals(Page page) => _page = page;

    /// <summary>Starts observing the current document and every document loaded afterwards.</summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_installed)
        {
            return;
        }

        await _page.Session.SendAsync(
            "Page.addScriptToEvaluateOnNewDocument", new { source = Observer, runImmediately = true }, cancellationToken).ConfigureAwait(false);
        await _page.EvaluateRemoteAsync(Observer, returnByValue: true, cancellationToken).ConfigureAwait(false);
        _installed = true;
    }

    /// <summary>The measurements of the current document so far.</summary>
    public async Task<WebVitalsReport> ReadAsync(CancellationToken cancellationToken = default)
    {
        await StartAsync(cancellationToken).ConfigureAwait(false);

        // Paint entries arrive some time after the frame is shown, so wait (up to one second) for the first ones.
        var remote = await _page.EvaluateRemoteAsync(
            """
            new Promise(resolve => {
              const deadline = performance.now() + 1000;
              const check = () => {
                const report = window.__webwrightVitals();
                if ((report.fcp !== null && report.lcp !== null) || performance.now() > deadline) resolve(report);
                else setTimeout(check, 50);
              };
              requestAnimationFrame(() => requestAnimationFrame(check));
            })
            """,
            returnByValue: true,
            cancellationToken).ConfigureAwait(false);
        var value = remote.GetProperty("value");
        var heap = await _page.Session.SendAsync("Runtime.getHeapUsage", null, cancellationToken).ConfigureAwait(false);

        double? Optional(string name) =>
            value.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

        var longTasks = value.TryGetProperty("longTasks", out var tasks)
            ? tasks.EnumerateArray()
                .Select(task => new LongTask(task.GetProperty("startTime").GetDouble(), task.GetProperty("duration").GetDouble()))
                .ToArray()
            : Array.Empty<LongTask>();

        return new WebVitalsReport(
            Optional("lcp"),
            Optional("cls") ?? 0,
            Optional("inp"),
            Optional("fcp"),
            Optional("ttfb"),
            value.GetProperty("requestCount").GetInt32(),
            (long)value.GetProperty("transferBytes").GetDouble(),
            value.GetProperty("domNodes").GetInt32(),
            (long)heap.GetProperty("usedSize").GetDouble())
        {
            LcpElement = value.TryGetProperty("lcpElement", out var element) && element.ValueKind == JsonValueKind.String ? element.GetString() : null,
            LongTasks = longTasks,
        };
    }
}
