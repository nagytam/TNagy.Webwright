using System.Text.RegularExpressions;

namespace TNagy.Webwright;

/// <summary>Assertions for broken resources, resource budgets and Content-Security-Policy violations.</summary>
public sealed partial class PageAssertions
{
    /// <summary>
    /// No request the page made failed or got an HTTP error status (400 and above). <paramref name="ignore"/> leaves out
    /// the requests whose URL matches it. See <see cref="ResourceAudit.BrokenAsync"/>.
    /// </summary>
    public Task ToHaveNoBrokenResourcesAsync(Regex? ignore = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toHaveNoBrokenResources()" + IgnoreSuffix(ignore), timeout, async ct =>
        {
            var report = await _page.Resources.BrokenAsync(ignore, ct).ConfigureAwait(false);
            var items = report.Resources.Select(r => r.ToString()).ToList();
            return (report.Passed, Describe(items, "broken resource"));
        }, cancellationToken);

    /// <summary>
    /// The requests made since the audit was last marked (or all the page's requests) stay within
    /// <paramref name="budget"/>. See <see cref="ResourceAudit.BudgetAsync"/>.
    /// </summary>
    public Task ToMeetResourceBudgetAsync(ResourceBudget budget, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(budget);
        return Verify("toMeetResourceBudget()", timeout, async ct =>
        {
            var report = await _page.Resources.BudgetAsync(budget, ct).ConfigureAwait(false);
            var items = report.Violations.Select(v => v.ToString()).ToList();
            return (report.Passed, items.Count == 0 ? report.ToString() : Describe(items, "budget violation"));
        }, cancellationToken);
    }

    /// <summary>
    /// No Content-Security-Policy violation was reported since <see cref="SecurityMonitor.StartAsync"/> was called on
    /// <see cref="Page.Security"/>. Each blocked resource or inline script counts as one.
    /// </summary>
    public Task ToHaveNoCspViolationsAsync(double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toHaveNoCspViolations()", timeout, ct =>
        {
            var monitor = _page.Security;
            if (!monitor.IsStarted)
            {
                throw new WebwrightException("Call Page.Security.StartAsync before the page loads, so that CSP violations are recorded.");
            }

            var items = monitor.CspViolations
                .Select(v => $"{(v.Url.Length == 0 ? "(inline)" : v.Url)} violates {v.Detail}")
                .ToList();
            return Task.FromResult<(bool?, string)>((items.Count == 0, Describe(items, "CSP violation")));
        }, cancellationToken);
}
