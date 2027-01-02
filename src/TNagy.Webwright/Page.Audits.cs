namespace TNagy.Webwright;

public sealed partial class Page
{
    private WebVitals? _webVitals;
    private CpuProfiler? _cpuProfiler;
    private SecurityMonitor? _security;
    private DomBreakpoints? _domBreakpoints;
    private PrivacyAudit? _privacy;

    /// <summary>Core Web Vitals (LCP, CLS, INP, FCP, TTFB) and page weight, for performance budgets.</summary>
    public WebVitals WebVitals => LazyInitializer.EnsureInitialized(ref _webVitals, () => new WebVitals(this));

    /// <summary>JavaScript CPU profiling.</summary>
    public CpuProfiler CpuProfiler => LazyInitializer.EnsureInitialized(ref _cpuProfiler, () => new CpuProfiler(this));

    /// <summary>Certificate details, CSP violations, mixed content and cookie issues.</summary>
    public SecurityMonitor Security => LazyInitializer.EnsureInitialized(ref _security, () => new SecurityMonitor(this));

    /// <summary>GDPR and cookie consent checks: what is set or contacted before the visitor chooses, and after a rejection.</summary>
    public PrivacyAudit Privacy => LazyInitializer.EnsureInitialized(ref _privacy, () => new PrivacyAudit(this));

    /// <summary>Records which script changed an element (DOM change breakpoints).</summary>
    public DomBreakpoints DomBreakpoints => LazyInitializer.EnsureInitialized(ref _domBreakpoints, () => new DomBreakpoints(this));

    /// <summary>CSS inspection: computed styles, matched rules and forced pseudo states.</summary>
    public CssInspector Css { get; }
}
